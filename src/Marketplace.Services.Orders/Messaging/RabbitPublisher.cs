using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Marketplace.Services.Orders.Messaging;

public class RabbitOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string User { get; set; } = "guest";
    public string Pass { get; set; } = "guest";
    public string Exchange { get; set; } = "orders";
    public string RoutingKey { get; set; } = "order.created";
}

public interface IRabbitPublisher
{
    void Publish<T>(T message);
}

public class RabbitPublisher : IRabbitPublisher, IDisposable
{
    private readonly IConnection _conn;
    private readonly IModel _channel;
    private readonly RabbitOptions _opt;

    public RabbitPublisher(IOptions<RabbitOptions> opt)
    {
        _opt = opt.Value;
        var factory = new ConnectionFactory
        {
            HostName = _opt.Host,
            Port = _opt.Port,
            UserName = _opt.User,
            Password = _opt.Pass,
            DispatchConsumersAsync = true
        };
        _conn = factory.CreateConnection("orders-publisher");
        _channel = _conn.CreateModel();

        // exchange və queue-nu (test üçün) bura-da deklarasiya edirik
        _channel.ExchangeDeclare(exchange: _opt.Exchange, type: ExchangeType.Direct, durable: true);

    }

    public void Publish<T>(T message)
    {
        var json = JsonSerializer.Serialize(message);
        var body = Encoding.UTF8.GetBytes(json);

        var props = _channel.CreateBasicProperties();
        props.ContentType = "application/json";
        props.DeliveryMode = 2; // persistent
        props.CorrelationId = Activity.Current?.GetBaggageItem("correlation.id")
         ?? Guid.NewGuid().ToString("N");
        _channel.BasicPublish(exchange: _opt.Exchange, routingKey: _opt.RoutingKey, basicProperties: props, body: body);
    }

    public void Dispose()
    {
        _channel?.Dispose();
        _conn?.Dispose();
    }
}
