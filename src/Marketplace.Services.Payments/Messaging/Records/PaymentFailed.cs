namespace Marketplace.Services.Payments.Messaging.Records;


public record PaymentFailed(
    Guid EventId,
    Guid OrderId,
    Guid UserId,
    decimal Amount,
    string Reason,
    DateTime OccurredAtUtc
);