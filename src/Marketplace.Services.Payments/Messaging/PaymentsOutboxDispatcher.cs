using Marketplace.Services.Payments.Data.Conetxts;
using Marketplace.Services.Payments.Data.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using System.Text;
using System.Text.Json;

namespace Marketplace.Services.Payments.Messaging;

public class PaymentsOutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConnection _conn;
    private readonly IModel _ch;
    private readonly RabbitOptions _opt;

    public PaymentsOutboxDispatcher(IServiceScopeFactory scopes, IOptions<RabbitOptions> opt)
    {
        _scopes = scopes;
        _opt = opt.Value;

        var cf = new ConnectionFactory
        {
            HostName = _opt.Host,
            Port = _opt.Port,
            UserName = _opt.User,
            Password = _opt.Pass,
            DispatchConsumersAsync = true
        };
        _conn = cf.CreateConnection("payments-outbox");
        _ch = _conn.CreateModel();

        // payments exchange + orders tərəfinin dinləyəcəyi queue-lar (test üçün auto-declare)
        _ch.ExchangeDeclare("payments", ExchangeType.Direct, durable: true);

    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

                var batch = await db.Outbox
                    .Where(x => x.Status == OutboxStatus.New)
                    .OrderBy(x => x.CreatedAtUtc)
                    .Take(100)
                    .ToListAsync(ct);

                foreach (var msg in batch)
                {
                    var routingKey = msg.EventType == "PaymentAuthorized" ? "payment.authorized" : "payment.failed";

                    try
                    {

                        var props = _ch.CreateBasicProperties();
                        props.ContentType = "application/json";
                        props.DeliveryMode = 2;
                        props.CorrelationId = msg.CorrelationId;

                        var root = JsonDocument.Parse(msg.Payload).RootElement;
                        var evtId = root.GetProperty("EventId").GetGuid();
                        props.MessageId = evtId.ToString();
                        props.Headers = new Dictionary<string, object> { ["type"] = msg.EventType };

                        var body = Encoding.UTF8.GetBytes(msg.Payload);
                        _ch.BasicPublish(exchange: "payments", routingKey: routingKey, basicProperties: props, body: body);

                        msg.Status = OutboxStatus.Published;
                        msg.LastError = null;
                        // (istəsən type header də qoy)
                    }
                    catch (Exception ex)
                    {
                        msg.Status = OutboxStatus.Failed;
                        msg.LastError = ex.Message;
                    }
                }

                if (batch.Count > 0)
                    await db.SaveChangesAsync(ct);
            }
            catch
            {
                // TODO: logger
            }

            await Task.Delay(Random.Shared.Next(1000, 2000), ct);
        }
    }

    public override void Dispose()
    { _ch?.Dispose(); _conn?.Dispose(); base.Dispose(); }
}