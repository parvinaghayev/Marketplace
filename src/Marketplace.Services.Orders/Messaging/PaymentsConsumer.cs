using Marketplace.Services.Orders.Data.Contexts;
using Marketplace.Services.Orders.Data.Entities;
using Marketplace.Services.Orders.Data.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Marketplace.Services.Orders.Messaging;

public class PaymentsConsumerOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string User { get; set; } = "guest";
    public string Pass { get; set; } = "guest";

    // Main exchange + routing keys (from Payments)
    public string PaymentsExchange { get; set; } = "payments";
    public string AuthorizedKey { get; set; } = "payment.authorized";
    public string FailedKey { get; set; } = "payment.failed";

    // Orders service queues (main)
    public string AuthorizedQueue { get; set; } = "orders.q.payment-authorized";
    public string FailedQueue { get; set; } = "orders.q.payment-failed";

    // DLX + DLQ (retry/poison)
    public string DlExchange { get; set; } = "payments.dlx";
    public string AuthorizedDlq { get; set; } = "orders.q.payment-authorized.dlq";
    public string FailedDlq { get; set; } = "orders.q.payment-failed.dlq";

    public ushort Prefetch { get; set; } = 64;
    public int MaxRetries { get; set; } = 3;
}

public class PaymentsConsumer : BackgroundService
{
    private readonly ILogger<PaymentsConsumer> _log;
    private readonly IServiceScopeFactory _scopes;
    private readonly PaymentsConsumerOptions _opt;

    private IConnection? _conn;
    private IModel? _ch;

    public PaymentsConsumer(
        ILogger<PaymentsConsumer> log,
        IServiceScopeFactory scopes,
        IOptions<PaymentsConsumerOptions> opt)
    { _log = log; _scopes = scopes; _opt = opt.Value; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // 1) Broker connection/channel
        var cf = new ConnectionFactory
        {
            HostName = _opt.Host,
            Port = _opt.Port,
            UserName = _opt.User,
            Password = _opt.Pass,
            DispatchConsumersAsync = true
        };
        _conn = cf.CreateConnection("orders-payments-consumer");
        _ch = _conn.CreateModel();

        // 2) Exchanges/Queues (durable) — main + DLX/DLQ
        _ch.ExchangeDeclare(_opt.PaymentsExchange, ExchangeType.Direct, durable: true);
        _ch.ExchangeDeclare(_opt.DlExchange, ExchangeType.Direct, durable: true);

        // DLQ-lar
        _ch.QueueDeclare(_opt.AuthorizedDlq, durable: true, exclusive: false, autoDelete: false);
        _ch.QueueDeclare(_opt.FailedDlq, durable: true, exclusive: false, autoDelete: false);
        _ch.QueueBind(_opt.AuthorizedDlq, _opt.DlExchange, _opt.AuthorizedKey);
        _ch.QueueBind(_opt.FailedDlq, _opt.DlExchange, _opt.FailedKey);

        // Main queues (DLX bağlı)
        _ch.QueueDeclare(_opt.AuthorizedQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = _opt.DlExchange,
                ["x-dead-letter-routing-key"] = _opt.AuthorizedKey
            });
        _ch.QueueDeclare(_opt.FailedQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-dead-letter-exchange"] = _opt.DlExchange,
                ["x-dead-letter-routing-key"] = _opt.FailedKey
            });

        _ch.QueueBind(_opt.AuthorizedQueue, _opt.PaymentsExchange, _opt.AuthorizedKey);
        _ch.QueueBind(_opt.FailedQueue, _opt.PaymentsExchange, _opt.FailedKey);

        // 3) Prefetch (back-pressure)
        _ch.BasicQos(0, _opt.Prefetch, global: false);

        // 4) Two push consumers (autoAck=false)
        StartConsumer(_opt.AuthorizedQueue, "PaymentAuthorized");
        StartConsumer(_opt.FailedQueue, "PaymentFailed");

        // 5) Keep process alive (no polling loop)
        await Task.Delay(Timeout.Infinite, ct);
    }

    private void StartConsumer(string queue, string eventType)
    {
        var consumer = new AsyncEventingBasicConsumer(_ch!);

        consumer.Received += async (_, ea) =>
        {
            // SABİT MessageId (PaymentsOutboxDispatcher -> props.MessageId = EventId)
            string msgId = ea.BasicProperties?.MessageId
                           ?? GetHeader(ea.BasicProperties, "message-id")
                           ?? Guid.NewGuid().ToString();
            string crlId = ea.BasicProperties.CorrelationId;
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
                //throw new Exception("TEST-TRANSIENT");

                // Idempotent: artıq emal olunubsa ACK et və çıx
                if (await db.Inbox.AnyAsync(x => x.MessageId == msgId))
                {
                    _ch!.BasicAck(ea.DeliveryTag, false);
                    return;
                }

                // Inbox → Received
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                db.Inbox.Add(new InboxMessage
                {
                    MessageId = msgId,
                    EventType = eventType,
                    Payload = json,
                    Status = InboxStatus.Received,
                    CorrelationId = crlId
                });
                await db.SaveChangesAsync();

                // Biznes loqika: Order status update
                var root = JsonDocument.Parse(json).RootElement;
                var orderId = root.GetProperty("OrderId").GetGuid();

                var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId);
                if (order is null)
                {
                    // Biznes xətası → requeue ETMƏ
                    var inboxFail = await db.Inbox.FirstAsync(x => x.MessageId == msgId);
                    inboxFail.Status = InboxStatus.Failed;
                    inboxFail.LastError = $"Order {orderId} not found";
                    inboxFail.ProcessedAtUtc = DateTime.UtcNow;
                    await db.SaveChangesAsync();

                    _log.LogWarning("Order {OrderId} not found; inbox marked Failed; ACK", orderId);
                    _ch!.BasicAck(ea.DeliveryTag, false);
                    return;
                }

                order.Status = eventType == "PaymentAuthorized" ? OrderStatus.Completed : OrderStatus.Cancelled;

                // Inbox → Processed
                var inbox = await db.Inbox.FirstAsync(x => x.MessageId == msgId);
                inbox.Status = InboxStatus.Processed;
                inbox.ProcessedAtUtc = DateTime.UtcNow;
                inbox.CorrelationId = crlId;
                await db.SaveChangesAsync();

                // Uğurlu emal → ACK
                _ch!.BasicAck(ea.DeliveryTag, false);
                _log.LogInformation("Order {OrderId} -> {Status}", orderId, order.Status);
            }
            catch (Exception ex)
            {
                // Transient error → Retry or DLQ
                _log.LogError(ex, "Consume error ({Event})", eventType);

                int retries = GetRetryCount(ea.BasicProperties);

                // Eyni MessageId-ni və header-ları saxla
                var props = _ch!.CreateBasicProperties();
                props.ContentType = ea.BasicProperties?.ContentType ?? "application/json";
                props.DeliveryMode = 2;
                props.CorrelationId = crlId;
                props.MessageId = ea.BasicProperties?.MessageId;
                props.Headers = ea.BasicProperties?.Headers != null
                    ? new Dictionary<string, object>(ea.BasicProperties.Headers)
                    : new Dictionary<string, object>();

                string rk = eventType == "PaymentAuthorized" ? _opt.AuthorizedKey : _opt.FailedKey;

                if (retries + 1 > _opt.MaxRetries)
                {
                    props.Headers["dead-letter-reason"] = "max-retries-exceeded";
                    _ch.BasicPublish(exchange: _opt.DlExchange, routingKey: rk, basicProperties: props, body: ea.Body);
                    _ch.BasicAck(ea.DeliveryTag, false);
                    _log.LogWarning("Moved to DLQ after {Retries} retries ({Event})", retries, eventType);
                }
                else
                {
                    props.Headers["x-retries"] = retries + 1;
                    _ch.BasicPublish(exchange: _opt.PaymentsExchange, routingKey: rk, basicProperties: props, body: ea.Body);
                    _ch.BasicAck(ea.DeliveryTag, false);
                    _log.LogInformation("Retry {Retry} scheduled for {Event}", retries + 1, eventType);
                }
            }
        };

        _ch!.BasicConsume(queue: queue, autoAck: false, consumer: consumer);
    }

    private static int GetRetryCount(IBasicProperties? props)
    {
        if (props?.Headers is null) return 0;
        if (!props.Headers.TryGetValue("x-retries", out var v)) return 0;
        try
        {
            return v switch
            {
                byte[] b when int.TryParse(Encoding.UTF8.GetString(b), out var n) => n,
                int n => n,
                long l => (int)l,
                string s when int.TryParse(s, out var n) => n,
                _ => 0
            };
        }
        catch { return 0; }
    }

    private static string? GetHeader(IBasicProperties props, string key)
    {
        if (props?.Headers is null || !props.Headers.TryGetValue(key, out var val)) return null;
        return val switch
        {
            byte[] b => Encoding.UTF8.GetString(b),
            string s => s,
            _ => val?.ToString()
        };
    }

    public override void Dispose()
    {
        try { _ch?.Close(); } catch { }
        try { _conn?.Close(); } catch { }
        base.Dispose();
    }
}

