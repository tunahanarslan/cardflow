namespace Cardflow.Core.Rules;

public sealed record Decision(bool Approved, string? Reason, string Detail);

/// <summary>Runs the rules in a fixed order. The first rule that objects gives the reason.</summary>
public sealed class DecisionEngine(RuleOptions options)
{
    private readonly IDecisionRule[] _rules =
    [
        new BlockedCategoryRule(options),
        new DuplicateRule(options),
        new TooManyAttemptsRule(options),
        new DailyLimitRule(),
    ];

    /// <summary>How far back <see cref="CardHistory.RecentAttempts"/> has to reach.</summary>
    public TimeSpan HistoryWindow { get; } =
        options.AttemptWindow > options.DuplicateWindow ? options.AttemptWindow : options.DuplicateWindow;

    public Decision Decide(TransactionMessage payment, CardHistory history)
    {
        foreach (var rule in _rules)
        {
            if (rule.Check(payment, history) is { } decline)
            {
                return new Decision(false, decline.Reason, decline.Detail);
            }
        }

        var spent = history.ApprovedTodayCents + payment.AmountCents;
        return new Decision(
            true,
            null,
            $"No rule objected. The card has now spent {Money.Format(spent)} of its daily limit of {Money.Format(history.DailyLimitCents)}.");
    }
}
