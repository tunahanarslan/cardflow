namespace Cardflow.Data;

public sealed class Card
{
    public required string Id { get; init; }
    public required string MaskedNumber { get; init; }
    public long DailyLimitCents { get; init; }
}

public sealed class CardTransaction
{
    public Guid Id { get; init; }
    public required string IdempotencyKey { get; init; }
    public required string CardId { get; init; }
    public Card? Card { get; init; }
    public long AmountCents { get; init; }
    public required string MerchantName { get; init; }
    public required string MerchantCategory { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Null until the worker has decided.</summary>
    public TransactionDecision? Decision { get; init; }
}

public sealed class TransactionDecision
{
    public Guid TransactionId { get; init; }
    public bool Approved { get; init; }
    public string? Reason { get; init; }
    public required string Detail { get; init; }
    public DateTimeOffset DecidedAt { get; init; }
}
