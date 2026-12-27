using Cardflow.Core.Rules;
using static Cardflow.UnitTests.Payments;

namespace Cardflow.UnitTests;

public class BlockedCategoryRuleTests
{
    private readonly BlockedCategoryRule _rule = new(Options);

    [Theory]
    [InlineData("7995")]
    [InlineData("6051")]
    public void Declines_a_blocked_category(string category)
    {
        var decline = _rule.Check(Payment(category: category), History());

        Assert.Equal(DeclineReasons.BlockedCategory, decline?.Reason);
        Assert.Contains(category, decline?.Detail);
    }

    [Fact]
    public void Allows_other_categories() =>
        Assert.Null(_rule.Check(Payment(category: "5411"), History()));
}

public class DuplicateRuleTests
{
    private readonly DuplicateRule _rule = new(Options);

    [Fact]
    public void Declines_the_same_amount_at_the_same_shop_inside_the_window()
    {
        var decline = _rule.Check(Payment(20_00, "Corner Grocery"), History(recent: Attempt(119, 20_00, "Corner Grocery")));

        Assert.Equal(DeclineReasons.Duplicate, decline?.Reason);
        Assert.Contains("€20.00 to Corner Grocery", decline?.Detail);
    }

    [Fact]
    public void Allows_it_again_when_the_window_is_over() =>
        Assert.Null(_rule.Check(Payment(20_00, "Corner Grocery"), History(recent: Attempt(120, 20_00, "Corner Grocery"))));

    [Fact]
    public void Allows_another_amount() =>
        Assert.Null(_rule.Check(Payment(20_00, "Corner Grocery"), History(recent: Attempt(10, 20_01, "Corner Grocery"))));

    [Fact]
    public void Allows_another_shop() =>
        Assert.Null(_rule.Check(Payment(20_00, "Corner Grocery"), History(recent: Attempt(10, 20_00, "Book Shop"))));

    [Fact]
    public void Allows_a_new_try_after_a_decline() =>
        Assert.Null(_rule.Check(
            Payment(20_00, "Corner Grocery"),
            History(recent: Attempt(10, 20_00, "Corner Grocery", approved: false))));
}

public class TooManyAttemptsRuleTests
{
    private readonly TooManyAttemptsRule _rule = new(Options);

    [Fact]
    public void Allows_the_fifth_attempt_in_a_minute() =>
        Assert.Null(_rule.Check(Payment(), History(recent: [Attempt(1), Attempt(2), Attempt(3), Attempt(4)])));

    [Fact]
    public void Declines_the_sixth_attempt_in_a_minute()
    {
        var decline = _rule.Check(
            Payment(), History(recent: [Attempt(1), Attempt(2), Attempt(3), Attempt(4), Attempt(59)]));

        Assert.Equal(DeclineReasons.TooManyAttempts, decline?.Reason);
        Assert.Contains("used 5 times in the 60 seconds", decline?.Detail);
    }

    [Fact]
    public void Does_not_count_attempts_that_are_a_minute_old() =>
        Assert.Null(_rule.Check(
            Payment(), History(recent: [Attempt(1), Attempt(2), Attempt(3), Attempt(4), Attempt(60)])));

    [Fact]
    public void Counts_declined_attempts_too()
    {
        var declined = Enumerable.Range(1, 5).Select(i => Attempt(i, approved: false)).ToArray();

        Assert.NotNull(_rule.Check(Payment(), History(recent: declined)));
    }

    [Fact]
    public void Does_not_count_payments_made_later()
    {
        // The worker can be behind: newer payments of the card may already be in the database.
        var later = Enumerable.Range(1, 9).Select(i => Attempt(-i)).ToArray();

        Assert.Null(_rule.Check(Payment(), History(recent: later)));
    }
}

public class DailyLimitRuleTests
{
    private readonly DailyLimitRule _rule = new();

    [Fact]
    public void Allows_a_payment_that_reaches_the_limit_exactly() =>
        Assert.Null(_rule.Check(Payment(100_00), History(approvedToday: 900_00)));

    [Fact]
    public void Declines_one_cent_over_the_limit()
    {
        var decline = _rule.Check(Payment(100_01), History(approvedToday: 900_00));

        Assert.Equal(DeclineReasons.LimitExceeded, decline?.Reason);
        Assert.Equal(
            "The card had already spent €900.00 today. With this payment of €100.01 it would go over its daily limit of €1,000.00.",
            decline?.Detail);
    }

    [Fact]
    public void Declines_a_single_payment_above_the_limit() =>
        Assert.NotNull(_rule.Check(Payment(1_000_01), History()));
}
