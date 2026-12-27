namespace Cardflow.Core.Rules;

/// <summary>The same words are used in the database, the API and the metric labels.</summary>
public static class DeclineReasons
{
    public const string BlockedCategory = "blocked_category";
    public const string Duplicate = "duplicate";
    public const string TooManyAttempts = "too_many_attempts";
    public const string LimitExceeded = "limit_exceeded";

    public static readonly string[] All = [BlockedCategory, Duplicate, TooManyAttempts, LimitExceeded];
}
