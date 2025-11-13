using Marketplace.Services.Payments.Data.Conetxts;
using Marketplace.Services.Payments.Data.Enums;

namespace Marketplace.Services.Payments.Data.Entities;


public class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string MessageId { get; set; } = string.Empty;   // eventId / header “message-id”
    public string EventType { get; set; } = string.Empty;   // "OrderCreated"
    public string Payload { get; set; } = string.Empty;     // raw JSON
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
    public InboxStatus Status { get; set; } = InboxStatus.Received;
    public string? LastError { get; set; }
    public string? CorrelationId { get; set; }



}