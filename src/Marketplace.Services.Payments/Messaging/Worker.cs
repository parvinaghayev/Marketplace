using Marketplace.Services.Payments.Data.Conetxts;
using Marketplace.Services.Payments.Data.Entities;
using Marketplace.Services.Payments.Data.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json; // <-- Outbox payload üçün

namespace Marketplace.Services.Payments.Messaging;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _log;
    private readonly IServiceScopeFactory _scopes;
    private readonly RabbitOptions _opt;

    private IConnection? _conn;
    private IModel? _ch;

    public Worker(ILogger<Worker> log, IServiceScopeFactory scopes, IOptions<RabbitOptions> opt)
    {
        _log = log;
        _scopes = scopes;
        _opt = opt.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // 1) Qoşul və kanalı hazırla
        var cf = new ConnectionFactory
        {
            HostName = _opt.Host,
            Port = _opt.Port,
            UserName = _opt.User,
            Password = _opt.Pass,
            DispatchConsumersAsync = true
        };
        _conn = cf.CreateConnection("payments-consumer");
        _ch = _conn.CreateModel();

        // 2) Exchanges və queues (durable) — DLQ ilə birlikdə
        // Main exchange: orders
        _ch.ExchangeDeclare(_opt.OrdersExchange, ExchangeType.Direct, durable: true);

        // DLX: _opt.Exchange (səndə belə adlandırılıb), DLQ: _opt.Queue
        _ch.ExchangeDeclare(_opt.Exchange, ExchangeType.Direct, durable: true);
        _ch.QueueDeclare(_opt.Queue, durable: true, exclusive: false, autoDelete: false);
        _ch.QueueBind(_opt.Queue, _opt.Exchange, _opt.OrderCreatedKey);

        // Main queue: payments.q.order-created  (DLX parametrləri ilə)
        _ch.QueueDeclare(_opt.OrdersQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = _opt.Exchange,
                ["x-dead-letter-routing-key"] = _opt.OrderCreatedKey
            });
        _ch.QueueBind(_opt.OrdersQueue, _opt.OrdersExchange, _opt.OrderCreatedKey);

        // 3) Prefetch (back-pressure)
        _ch.BasicQos(0, _opt.Prefetch, global: false);

        // 4) PUSH consumer (polling/while YOX)
        var consumer = new AsyncEventingBasicConsumer(_ch);
        consumer.Received += async (_, ea) =>
        {
            // message-id (idempotency üçün)
            string msgId = GetHeader(ea.BasicProperties, "message-id")
                           ?? GetHeader(ea.BasicProperties, "EventId")
                           ?? Guid.NewGuid().ToString();

            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
                var crlId = ea.BasicProperties.CorrelationId;
                // Idempotent: eyni mesajı təkrar emal etmə
                bool exists = await db.Inbox.AnyAsync(x => x.MessageId == msgId, ct);
                if (exists)
                {
                    _log.LogInformation("Skip duplicate {MsgId}", msgId);
                    _ch!.BasicAck(ea.DeliveryTag, multiple: false);
                    return;
                }

                // Mesajı Inbox-a yaz
                var payload = Encoding.UTF8.GetString(ea.Body.ToArray());

                db.Inbox.Add(new InboxMessage
                {
                    MessageId = msgId,
                    EventType = "OrderCreated",
                    Payload = payload,
                    Status = InboxStatus.Received,
                    CorrelationId = crlId
                });
                await db.SaveChangesAsync(ct);

                // (burada real biznes loqikanı icra edərsən)
                var row = await db.Inbox.SingleAsync(x => x.MessageId == msgId, ct);
                row.Status = InboxStatus.Processed;
                row.ProcessedAtUtc = DateTime.UtcNow;

                // >>> OUTBOX: payment.authorized / payment.failed (simulyasiya)
                var doc = JsonDocument.Parse(payload).RootElement;
                var orderId = doc.GetProperty("OrderId").GetGuid();
                var userId = doc.GetProperty("UserId").GetGuid();
                var amount = doc.GetProperty("TotalAmount").GetDecimal();

                var ok = Random.Shared.Next(0, 10) != 0; // 90% success

                if (ok)
                {
                    var evt = new
                    {
                        EventId = Guid.NewGuid(),
                        OrderId = orderId,
                        UserId = userId,
                        Amount = amount,
                        OccurredAtUtc = DateTime.UtcNow
                    };

                    db.Outbox.Add(new OutboxMessage
                    {
                        AggregateId = orderId.ToString(),
                        EventType = "PaymentAuthorized",
                        Payload = JsonSerializer.Serialize(evt),
                        Headers = JsonSerializer.Serialize(new
                        {
                            CorrelationId = orderId.ToString(),
                            TraceId = GetHeader(ea.BasicProperties, "traceparent") ?? Guid.NewGuid().ToString()
                        }),
                        Status = OutboxStatus.New,
                        Id = evt.EventId,
                        CorrelationId = crlId
                    });
                }
                else
                {
                    var evt = new
                    {
                        EventId = Guid.NewGuid(),
                        OrderId = orderId,
                        UserId = userId,
                        Amount = amount,
                        Reason = "card_declined",
                        OccurredAtUtc = DateTime.UtcNow
                    };

                    db.Outbox.Add(new OutboxMessage
                    {
                        AggregateId = orderId.ToString(),
                        EventType = "PaymentFailed",
                        Payload = JsonSerializer.Serialize(evt),
                        Headers = JsonSerializer.Serialize(new
                        {
                            CorrelationId = orderId.ToString(),
                            TraceId = GetHeader(ea.BasicProperties, "traceparent") ?? Guid.NewGuid().ToString()
                        }),
                        Status = OutboxStatus.New,
                        Id = evt.EventId,
                        CorrelationId = crlId
                    });
                }

                // Inbox update + Outbox insert birlikdə yazılsın
                await db.SaveChangesAsync(ct);

                // Uğurla bitdisə ACK
                _ch!.BasicAck(ea.DeliveryTag, multiple: false);
                //_log.LogInformation("ACK {MsgId}", msgId);
            }
            catch (Exception ex)
            {
                // Xəta — hazırda requeue=true (retry üçün).
                // DLQ strategiyasına keçəndə burada republish/Nack-DLX edəcəyik.
                _log.LogError(ex, "Consume failed {MsgId}", msgId);
                _ch!.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
            }
        };

        _ch.BasicConsume(queue: _opt.OrdersQueue, autoAck: false, consumer: consumer);

        // Proses sadəcə yaşayır (push model), dövr YOX
        await Task.Delay(Timeout.Infinite, ct);
    }

    private static string? GetHeader(IBasicProperties props, string key)
    {
        if (props.Headers is null || !props.Headers.TryGetValue(key, out var val)) return null;
        return val switch
        {
            byte[] b => Encoding.UTF8.GetString(b),
            string s => s,
            _ => val.ToString()
        };
    }

    public override void Dispose()
    {
        try { _ch?.Close(); } catch { }
        try { _conn?.Close(); } catch { }
        base.Dispose();
    }
}
