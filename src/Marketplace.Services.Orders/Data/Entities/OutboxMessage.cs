using Marketplace.Services.Orders.Data.Enums;

namespace Marketplace.Services.Orders.Data.Entities;

public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string AggregateType { get; set; } = "Order";
    public string AggregateId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;   // "OrderCreated"
    public string Payload { get; set; } = string.Empty;     // JSON
    public string Headers { get; set; } = string.Empty;     // JSON
    public OutboxStatus Status { get; set; } = OutboxStatus.New;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? LastError { get; set; }
    public string? CorrelationId { get; set; }

}
