namespace Marketplace.Services.Payments.Messaging.Records;

public record PaymentAuthorized(
    Guid EventId,
    Guid OrderId,
    Guid UserId,
    decimal Amount,
    DateTime OccurredAtUtc
);
