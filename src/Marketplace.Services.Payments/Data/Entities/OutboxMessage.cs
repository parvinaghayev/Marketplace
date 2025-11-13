using Marketplace.Services.Payments.Data.Enums;

namespace Marketplace.Services.Payments.Data.Entities;

public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string AggregateId { get; set; } = "";     // OrderId
    public string EventType { get; set; } = "";       // PaymentAuthorized/Failed
    public string Payload { get; set; } = "";         // JSON
    public string Headers { get; set; } = "";         // JSON (traceId, correlationId)
    public OutboxStatus Status { get; set; } = OutboxStatus.New;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? LastError { get; set; }
    public string? CorrelationId { get; set; }

}