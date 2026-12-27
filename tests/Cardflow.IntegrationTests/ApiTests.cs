using System.Net;
using System.Net.Http.Json;
using Cardflow.Api;
using Cardflow.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cardflow.IntegrationTests;

public class ApiTests(CardflowFixture app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Accepts_a_payment_and_shows_the_decision_later()
    {
        var card = app.NewCard();

        using var response = await app.SendAsync(card, 12_50);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await CardflowFixture.ReadAsync<TransactionResponse>(response);
        Assert.Equal("pending", accepted.Status);
        Assert.EndsWith($"/api/transactions/{accepted.Id}", response.Headers.Location?.ToString());

        var decided = await app.WaitForDecisionAsync(accepted.Id);
        Assert.Equal("approved", decided.Status);
        Assert.Equal("**** " + card[^4..], decided.MaskedNumber);
        Assert.Contains("€12.50 of its daily limit", decided.Decision!.Detail);
    }

    [Fact]
    public async Task Returns_the_first_transaction_when_the_key_is_sent_again()
    {
        var card = app.NewCard();
        var key = Guid.NewGuid().ToString();

        using var first = await app.SendAsync(card, key: key);
        using var second = await app.SendAsync(card, key: key);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("true", second.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(
            (await CardflowFixture.ReadAsync<TransactionResponse>(first)).Id,
            (await CardflowFixture.ReadAsync<TransactionResponse>(second)).Id);
    }

    [Fact]
    public async Task Creates_one_transaction_when_the_same_key_arrives_ten_times_at_once()
    {
        var card = app.NewCard();
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => app.SendAsync(card, key: key)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        await using var db = app.OpenDatabase();
        Assert.Equal(1, await db.Transactions.CountAsync(t => t.CardId == card, Ct));
    }

    [Fact]
    public async Task Refuses_a_known_key_with_another_body()
    {
        var card = app.NewCard();
        var key = Guid.NewGuid().ToString();
        using var first = await app.SendAsync(card, 10_00, key: key);

        using var second = await app.SendAsync(card, 99_00, key: key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
    }

    [Theory]
    [InlineData("card_0001", 0, "Shop", "5411", "key-12345678")]
    [InlineData("card_0001", -5, "Shop", "5411", "key-12345678")]
    [InlineData("card_0001", 100, "", "5411", "key-12345678")]
    [InlineData("card_0001", 100, "Shop", "54", "key-12345678")]
    [InlineData("card_0000", 100, "Shop", "5411", "key-12345678")]
    [InlineData("card_0001", 100, "Shop", "5411", "short")]
    public async Task Refuses_invalid_input(string card, long amount, string merchant, string category, string key)
    {
        using var response = await app.SendAsync(card, amount, merchant, category, key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Refuses_a_payment_without_an_idempotency_key()
    {
        using var response = await app.Client.PostAsJsonAsync(
            "/api/transactions", new CreateTransactionRequest("card_0001", 100, "Shop", "5411"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Recovers_when_kafka_was_away_during_the_first_try()
    {
        var card = app.NewCard();
        var key = Guid.NewGuid().ToString();
        await using var api = app.Api.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton<KafkaTransactionPublisher>();
            services.AddSingleton<ITransactionPublisher, FailsOncePublisher>();
        }));
        using var client = api.CreateClient();

        using var first = await app.SendAsync(card, key: key, client: client);
        using var second = await app.SendAsync(card, key: key, client: client);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var transaction = await CardflowFixture.ReadAsync<TransactionResponse>(second);
        Assert.Equal("approved", (await app.WaitForDecisionAsync(transaction.Id)).Status);
    }

    [Fact]
    public async Task Filters_and_pages_the_list()
    {
        var card = app.NewCard();
        await app.PayAsync(card, 1_00, "Shop A");
        await app.PayAsync(card, 2_00, "Shop B");
        await app.PayAsync(card, 3_00, "Shop C", category: "7995");

        var all = await ListAsync($"cardId={card}&pageSize=2");
        Assert.Equal(3, all.Total);
        Assert.Equal(["Shop C", "Shop B"], all.Items.Select(t => t.MerchantName));
        var lastPage = await ListAsync($"cardId={card}&pageSize=2&page=2");
        Assert.Equal(["Shop A"], lastPage.Items.Select(t => t.MerchantName));

        Assert.Equal(2, (await ListAsync($"cardId={card}&status=approved")).Total);
        Assert.Equal(1, (await ListAsync($"cardId={card}&status=declined")).Total);
        Assert.Equal(1, (await ListAsync($"cardId={card}&reason=blocked_category")).Total);
        Assert.Equal(0, (await ListAsync($"cardId={card}&status=pending")).Total);
    }

    [Theory]
    [InlineData("/api/transactions?status=unknown", HttpStatusCode.BadRequest)]
    [InlineData("/api/transactions?pageSize=1000", HttpStatusCode.BadRequest)]
    [InlineData("/api/transactions/0194661c-7f00-7000-8000-000000000001", HttpStatusCode.NotFound)]
    public async Task Answers_bad_reads_with_the_right_status(string url, HttpStatusCode expected)
    {
        using var response = await app.Client.GetAsync(url, Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<TransactionPage> ListAsync(string query) =>
        (await app.Client.GetFromJsonAsync<TransactionPage>($"/api/transactions?{query}", Ct))!;

    private sealed class FailsOncePublisher(KafkaTransactionPublisher real) : ITransactionPublisher
    {
        private int _calls;

        public Task PublishAsync(TransactionMessage message) =>
            Interlocked.Increment(ref _calls) == 1
                ? throw new PublishFailedException("Kafka is away (test).")
                : real.PublishAsync(message);
    }
}
