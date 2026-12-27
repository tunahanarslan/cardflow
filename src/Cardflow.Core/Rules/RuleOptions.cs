namespace Cardflow.Core.Rules;

public sealed class RuleOptions
{
    /// <summary>Four digit merchant category codes that are always declined.</summary>
    public string[] BlockedCategories { get; set; } = [];

    /// <summary>How many payments one card may try inside <see cref="AttemptWindow"/>.</summary>
    public int MaxAttempts { get; set; } = 5;

    public TimeSpan AttemptWindow { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The same card, shop and amount inside this window counts as a double charge.</summary>
    public TimeSpan DuplicateWindow { get; set; } = TimeSpan.FromSeconds(120);
}
