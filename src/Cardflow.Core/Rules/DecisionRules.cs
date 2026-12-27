namespace Cardflow.Core.Rules;

public sealed record Decline(string Reason, string Detail);

public interface IDecisionRule
{
    /// <summary>Returns null when the rule has nothing against the payment.</summary>
    Decline? Check(TransactionMessage payment, CardHistory history);
}

public sealed class BlockedCategoryRule(RuleOptions options) : IDecisionRule
{
    public Decline? Check(TransactionMessage payment, CardHistory history) =>
        options.BlockedCategories.Contains(payment.MerchantCategory)
            ? new Decline(
                DeclineReasons.BlockedCategory,
                $"This card cannot be used at shops with merchant category {payment.MerchantCategory}.")
            : null;
}

public sealed class DuplicateRule(RuleOptions options) : IDecisionRule
{
    public Decline? Check(TransactionMessage payment, CardHistory history)
    {
        // Only an approved payment took money. Trying again after a decline is not a double charge.
        var alreadyPaid = history.Within(options.DuplicateWindow, payment.CreatedAt).Any(a =>
            a.Approved && a.AmountCents == payment.AmountCents && a.MerchantName == payment.MerchantName);

        return alreadyPaid
            ? new Decline(
                DeclineReasons.Duplicate,
                $"The card already paid {Money.Format(payment.AmountCents)} to {payment.MerchantName} " +
                $"less than {options.DuplicateWindow.TotalSeconds:0} seconds earlier. This looks like a double charge.")
            : null;
    }
}

public sealed class TooManyAttemptsRule(RuleOptions options) : IDecisionRule
{
    public Decline? Check(TransactionMessage payment, CardHistory history)
    {
        var earlier = history.Within(options.AttemptWindow, payment.CreatedAt).Count();

        return earlier >= options.MaxAttempts
            ? new Decline(
                DeclineReasons.TooManyAttempts,
                $"The card was used {earlier} times in the {options.AttemptWindow.TotalSeconds:0} seconds before this payment. " +
                $"The maximum is {options.MaxAttempts}.")
            : null;
    }
}

public sealed class DailyLimitRule : IDecisionRule
{
    public Decline? Check(TransactionMessage payment, CardHistory history) =>
        history.ApprovedTodayCents + payment.AmountCents > history.DailyLimitCents
            ? new Decline(
                DeclineReasons.LimitExceeded,
                $"The card had already spent {Money.Format(history.ApprovedTodayCents)} today. " +
                $"With this payment of {Money.Format(payment.AmountCents)} it would go over " +
                $"its daily limit of {Money.Format(history.DailyLimitCents)}.")
            : null;
}
