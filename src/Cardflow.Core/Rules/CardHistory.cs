namespace Cardflow.Core.Rules;

public sealed record PreviousAttempt(long AmountCents, string MerchantName, DateTimeOffset CreatedAt, bool Approved);

/// <summary>Everything the rules need to know about a card. The worker loads it, the rules only read it.</summary>
public sealed record CardHistory(
    long DailyLimitCents,
    long ApprovedTodayCents,
    IReadOnlyList<PreviousAttempt> RecentAttempts)
{
    /// <summary>
    /// Attempts in the window that ends at <paramref name="moment"/>. The window follows the time the payment was
    /// made, not the time the worker reads it, so a backlog in Kafka does not change any decision.
    /// </summary>
    public IEnumerable<PreviousAttempt> Within(TimeSpan window, DateTimeOffset moment) =>
        RecentAttempts.Where(a => a.CreatedAt > moment - window && a.CreatedAt <= moment);
}
