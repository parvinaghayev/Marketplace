using Marketplace.Services.Orders.Data.Enums;

namespace Marketplace.Services.Orders.Data.Entities;

public class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string MessageId { get; set; } = "";
    public string EventType { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
    public InboxStatus Status { get; set; } = InboxStatus.Received;
    public string? LastError { get; set; }
    public string? CorrelationId { get; set; }

}