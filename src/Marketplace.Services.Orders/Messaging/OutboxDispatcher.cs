// DİQQƏT: buradakı using sənin real namespace-inlə eyni olmalıdır:
using Marketplace.Services.Orders.Data; // əgər səndə Data.Contexts-dirsə, onu yaz
using Marketplace.Services.Orders.Data.Contexts;
using Marketplace.Services.Orders.Data.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using System.Text;

namespace Marketplace.Services.Orders.Messaging;

public class OutboxDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConnection _conn;
    private readonly IModel _ch;
    private readonly RabbitOptions _opt;

    public OutboxDispatcher(IServiceScopeFactory scopes, IOptions<RabbitOptions> opt)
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

        _conn = cf.CreateConnection("orders-outbox");
        _ch = _conn.CreateModel();

        // test üçün auto-declare
        _ch.ExchangeDeclare(_opt.Exchange, ExchangeType.Direct, durable: true);

    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

                var batch = await db.Outbox
                    .Where(o => o.Status == OutboxStatus.New)
                    .OrderBy(o => o.CreatedAt)
                    .Take(100)
                    .ToListAsync(stoppingToken);

                foreach (var msg in batch)
                {
                    try
                    {
                        var body = Encoding.UTF8.GetBytes(msg.Payload);
                        var props = _ch.CreateBasicProperties();
                        props.ContentType = "application/json";
                        props.DeliveryMode = 2; // persistent
                        props.CorrelationId = msg.CorrelationId;
                        _ch.BasicPublish(_opt.Exchange, _opt.RoutingKey, props, body);

                        msg.Status = OutboxStatus.Published;
                        msg.LastError = null;
                    }
                    catch (Exception ex)
                    {
                        msg.Status = OutboxStatus.Failed;
                        msg.LastError = ex.Message;
                    }
                }

                if (batch.Count > 0)
                    await db.SaveChangesAsync(stoppingToken);
            }
            catch
            {
                // buraya logger əlavə edəcəyik
            }

            await Task.Delay(1000, stoppingToken);
        }
    }

    public override void Dispose()
    {
        _ch?.Dispose();
        _conn?.Dispose();
        base.Dispose();
    }
}
