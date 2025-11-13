namespace Marketplace.Services.Payments.Messaging;

public class RabbitOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string User { get; set; } = "guest";
    public string Pass { get; set; } = "guest";

    public string OrdersExchange { get; set; } = "orders";
    public string OrderCreatedKey { get; set; } = "order.created";
    public string OrdersQueue { get; set; } = "payments.q.order-created";
    public string RoutingKey { get; set; } = "order.created";


    public string Exchange { get; set; } = "dlx";
    public string Queue { get; set; } = "payments.q.order-created.dlq";

    public int MaxRetries { get; set; } = 3;
    public ushort Prefetch { get; set; } = 64;
}