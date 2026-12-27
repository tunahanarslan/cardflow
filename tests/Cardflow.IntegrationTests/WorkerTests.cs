using System.Text;
using Cardflow.Api;
using Cardflow.Core;
using Cardflow.Core.Rules;
using Cardflow.Data;
using Microsoft.EntityFrameworkCore;

namespace Cardflow.IntegrationTests;

public class WorkerTests(CardflowFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Declines_when_the_daily_limit_would_be_passed()
    {
        var card = app.NewCard();

        var first = await app.PayAsync(card, 600_00, "Laptop Shop");
        var second = await app.PayAsync(card, 600_00, "Phone Shop");
        var third = await app.PayAsync(card, 400_00, "Bike Shop");

        Assert.Equal("approved", first.Status);
        Assert.Equal(DeclineReasons.LimitExceeded, second.Decision?.Reason);
        Assert.Equal("approved", third.Status);
    }

    [Fact]
    public async Task Declines_the_sixth_payment_in_a_minute()
    {
        var card = app.NewCard();

        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal("approved", (await app.PayAsync(card, i * 100, "Vending Machine")).Status);
        }

        Assert.Equal(DeclineReasons.TooManyAttempts, (await app.PayAsync(card, 600, "Vending Machine")).Decision?.Reason);
    }

    [Fact]
    public async Task Declines_a_double_charge_with_a_new_key()
    {
        var card = app.NewCard();

        var first = await app.PayAsync(card, 45_00, "Restaurant");
        var second = await app.PayAsync(card, 45_00, "Restaurant");

        Assert.Equal("approved", first.Status);
        Assert.Equal(DeclineReasons.Duplicate, second.Decision?.Reason);
    }

    [Fact]
    public async Task Uses_the_card_as_message_key_so_its_payments_stay_in_order()
    {
        var card = app.NewCard();
        await app.PayAsync(card, 1_00, "Shop A");
        await app.PayAsync(card, 2_00, "Shop B");

        var messages = app.ReadTopic(Topics.Transactions)
            .Where(m => m.Message.Key == card)
            .Select(m => TransactionMessage.Parse(m.Message.Value).MerchantName);

        Assert.Equal(["Shop A", "Shop B"], messages);
    }

    [Fact]
    public async Task Makes_one_decision_when_kafka_delivers_a_message_again()
    {
        var card = app.NewCard();
        var paid = await app.PayAsync(card);

        await app.PublishRawAsync(card, MessageFor(paid).ToBytes(), copies: 3);

        // Same card means same partition, so when this one is decided the copies were read before it.
        await app.PayAsync(card, 7_00, "After The Copies");
        await using var db = app.OpenDatabase();
        var decision = await db.Decisions.SingleAsync(d => d.TransactionId == paid.Id, Ct);
        Assert.Equal(paid.Decision!.DecidedAt, decision.DecidedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Makes_one_decision_when_two_workers_hold_the_same_message()
    {
        var payment = await StoreOnlyAsync(app.NewCard(), 10_00, "Shop");

        var results = await Task.WhenAll(
            app.NewDecider().DecideAsync(payment, Ct),
            app.NewDecider().DecideAsync(payment, Ct));

        Assert.Single(results, r => r is not null);
        Assert.Single(results, r => r is null);
    }

    [Fact]
    public async Task Does_not_spend_the_limit_twice_when_two_workers_hold_one_card()
    {
        var card = app.NewCard();
        var first = await StoreOnlyAsync(card, 600_00, "Laptop Shop");
        var second = await StoreOnlyAsync(card, 600_00, "Phone Shop");

        var results = await Task.WhenAll(
            app.NewDecider().DecideAsync(first, Ct),
            app.NewDecider().DecideAsync(second, Ct));

        Assert.Single(results, r => r!.Approved);
        Assert.Single(results, r => r!.Reason == DeclineReasons.LimitExceeded);
    }

    [Fact]
    public async Task Moves_a_broken_message_aside_and_keeps_going()
    {
        var card = app.NewCard();
        var broken = Encoding.UTF8.GetBytes("this is not json");

        await app.PublishRawAsync(card, broken);
        var next = await app.PayAsync(card);

        Assert.Equal("approved", next.Status);
        var deadLetter = await app.FindDeadLetterAsync(card);
        Assert.Equal(broken, deadLetter.Message.Value);
        Assert.Contains("not a valid transaction", Header(deadLetter.Message.Headers, "error"));
        Assert.StartsWith(Topics.Transactions + "/", Header(deadLetter.Message.Headers, "source"));
    }

    [Fact]
    public async Task Moves_a_message_about_an_unknown_transaction_aside()
    {
        var card = app.NewCard();
        var ghost = new TransactionMessage(Guid.NewGuid(), card, 100, "Shop", "5411", DateTimeOffset.UtcNow);

        await app.PublishRawAsync(card, ghost.ToBytes());

        var deadLetter = await app.FindDeadLetterAsync(card);
        Assert.Contains("There is no transaction", Header(deadLetter.Message.Headers, "error"));
    }

    [Fact]
    public async Task Tries_again_when_the_database_was_away()
    {
        var card = app.NewCard();
        app.Faults.FailNext(card, times: 2);

        var payment = await app.PayAsync(card);

        Assert.Equal("approved", payment.Status);
        Assert.Equal(0, app.Faults.FailuresLeft(card));
    }

    private static string Header(Confluent.Kafka.Headers headers, string name) =>
        Encoding.UTF8.GetString(headers.GetLastBytes(name));

    private static TransactionMessage MessageFor(TransactionResponse t) =>
        new(t.Id, t.CardId, t.AmountCents, t.MerchantName, t.MerchantCategory, t.CreatedAt);

    /// <summary>Writes the row but publishes nothing, so the test can play the worker itself.</summary>
    private async Task<TransactionMessage> StoreOnlyAsync(string card, long amountCents, string merchant)
    {
        var message = new TransactionMessage(Guid.CreateVersion7(), card, amountCents, merchant, "5411", DateTimeOffset.UtcNow);
        await using var db = app.OpenDatabase();
        db.Transactions.Add(new CardTransaction
        {
            Id = message.TransactionId,
            IdempotencyKey = Guid.NewGuid().ToString(),
            CardId = card,
            AmountCents = amountCents,
            MerchantName = merchant,
            MerchantCategory = message.MerchantCategory,
            CreatedAt = message.CreatedAt,
        });
        await db.SaveChangesAsync(Ct);
        return message;
    }
}
