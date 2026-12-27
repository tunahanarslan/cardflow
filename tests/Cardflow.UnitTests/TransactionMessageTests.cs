using System.Text;
using Cardflow.Core;
using static Cardflow.UnitTests.Payments;

namespace Cardflow.UnitTests;

public class TransactionMessageTests
{
    [Fact]
    public void Survives_a_round_trip()
    {
        var payment = Payment();

        Assert.Equal(payment, TransactionMessage.Parse(payment.ToBytes()));
    }

    [Fact]
    public void Turns_another_time_zone_into_utc()
    {
        var payment = Payment() with { CreatedAt = new DateTimeOffset(2026, 1, 15, 15, 0, 0, TimeSpan.FromHours(3)) };

        var parsed = TransactionMessage.Parse(payment.ToBytes());

        Assert.Equal(TimeSpan.Zero, parsed.CreatedAt.Offset);
        Assert.Equal(Noon, parsed.CreatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("""{"transactionId":"0194661c-7f00-7000-8000-000000000001"}""")]
    [InlineData("""{"transactionId":"0194661c-7f00-7000-8000-000000000001","cardId":null,"amountCents":100,"merchantName":"A","merchantCategory":"5411","createdAt":"2026-01-15T12:00:00Z"}""")]
    [InlineData("""{"transactionId":"0194661c-7f00-7000-8000-000000000001","cardId":"card_0001","amountCents":0,"merchantName":"A","merchantCategory":"5411","createdAt":"2026-01-15T12:00:00Z"}""")]
    public void Rejects_what_it_cannot_use(string body) =>
        Assert.Throws<UnprocessableMessageException>(() => TransactionMessage.Parse(Encoding.UTF8.GetBytes(body)));

    [Fact]
    public void Rejects_a_message_without_a_value() =>
        Assert.Throws<UnprocessableMessageException>(() => TransactionMessage.Parse(null));
}
