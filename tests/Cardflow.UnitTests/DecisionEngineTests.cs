using Cardflow.Core.Rules;
using static Cardflow.UnitTests.Payments;

namespace Cardflow.UnitTests;

public class DecisionEngineTests
{
    private readonly DecisionEngine _engine = new(Options);

    [Fact]
    public void Approves_when_no_rule_objects()
    {
        var decision = _engine.Decide(Payment(20_00), History(approvedToday: 30_00));

        Assert.True(decision.Approved);
        Assert.Null(decision.Reason);
        Assert.Contains("€50.00 of its daily limit of €1,000.00", decision.Detail);
    }

    [Fact]
    public void Gives_the_first_reason_when_several_rules_object()
    {
        // Blocked category, over the limit and too many attempts at once.
        var attempts = Enumerable.Range(1, 8).Select(i => Attempt(i)).ToArray();

        var decision = _engine.Decide(Payment(5_000_00, category: "7995"), History(0, attempts));

        Assert.False(decision.Approved);
        Assert.Equal(DeclineReasons.BlockedCategory, decision.Reason);
    }

    [Fact]
    public void Asks_for_history_as_long_as_the_longest_window() =>
        Assert.Equal(TimeSpan.FromSeconds(120), _engine.HistoryWindow);
}
