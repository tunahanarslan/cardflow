using Cardflow.Core;
using Cardflow.Core.Rules;

namespace Cardflow.UnitTests;

/// <summary>Small builders, so each test only shows the values it is about.</summary>
internal static class Payments
{
    public static readonly DateTimeOffset Noon = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    public static readonly RuleOptions Options = new()
    {
        BlockedCategories = ["7995", "6051"],
        MaxAttempts = 5,
        AttemptWindow = TimeSpan.FromSeconds(60),
        DuplicateWindow = TimeSpan.FromSeconds(120),
    };

    public static TransactionMessage Payment(
        long amountCents = 20_00, string merchant = "Corner Grocery", string category = "5411") =>
        new(Guid.NewGuid(), "card_0001", amountCents, merchant, category, Noon);

    public static CardHistory History(long approvedToday = 0, params PreviousAttempt[] recent) =>
        new(1_000_00, approvedToday, recent);

    public static PreviousAttempt Attempt(
        double secondsEarlier, long amountCents = 5_00, string merchant = "Bus Ticket", bool approved = true) =>
        new(amountCents, merchant, Noon.AddSeconds(-secondsEarlier), approved);
}
