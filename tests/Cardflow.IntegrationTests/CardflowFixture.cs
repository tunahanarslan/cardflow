using System.Collections.Concurrent;
using System.Net.Http.Json;
using Cardflow.Api;
using Cardflow.Core;
using Cardflow.Data;
using Cardflow.Worker;
using Confluent.Kafka;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Cardflow.IntegrationTests.CardflowFixture))]

namespace Cardflow.IntegrationTests;

/// <summary>
/// Starts one real Kafka, one real PostgreSQL, the API and the worker for all tests.
/// Every test takes its own card, so the tests do not see each other's payments.
/// </summary>
public sealed class CardflowFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();

    private readonly KafkaContainer _kafka = new KafkaBuilder("apache/kafka:4.4.0")
        .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx256m")
        .Build();

    private int _lastCard;
    private IHost? _worker;

    public WebApplicationFactory<CreateTransactionRequest> Api { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    internal FaultyDecider Faults { get; private set; } = null!;

    public string KafkaAddress => _kafka.GetBootstrapAddress();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _kafka.StartAsync());

        Api = new WebApplicationFactory<CreateTransactionRequest>().WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString())
            .UseSetting("Kafka:BootstrapServers", KafkaAddress));
        Client = Api.CreateClient();

        _worker = BuildWorker();
        await _worker.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync();
            _worker.Dispose();
        }

        await Api.DisposeAsync();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _kafka.DisposeAsync().AsTask());
    }

    public string NewCard() => $"card_{Interlocked.Increment(ref _lastCard):0000}";

    public CardflowDbContext OpenDatabase() =>
        new(new DbContextOptionsBuilder<CardflowDbContext>().UseNpgsql(_postgres.GetConnectionString()).Options);

    public ITransactionDecider NewDecider() =>
        ActivatorUtilities.CreateInstance<TransactionDecider>(_worker!.Services);

    public async Task<HttpResponseMessage> SendAsync(
        string card,
        long amountCents = 20_00,
        string merchant = "Corner Grocery",
        string category = "5411",
        string? key = null,
        HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/transactions")
        {
            Content = JsonContent.Create(new CreateTransactionRequest(card, amountCents, merchant, category)),
        };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await (client ?? Client).SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Sends a payment and waits for its decision.</summary>
    public async Task<TransactionResponse> PayAsync(
        string card, long amountCents = 20_00, string merchant = "Corner Grocery", string category = "5411")
    {
        using var response = await SendAsync(card, amountCents, merchant, category);
        response.EnsureSuccessStatusCode();
        var accepted = await ReadAsync<TransactionResponse>(response);
        return await WaitForDecisionAsync(accepted.Id);
    }

    public async Task<TransactionResponse> WaitForDecisionAsync(Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var transaction = await Client.GetFromJsonAsync<TransactionResponse>(
                $"/api/transactions/{id}", TestContext.Current.CancellationToken);
            if (transaction!.Decision is not null)
            {
                return transaction;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"Transaction {id} got no decision within 30 seconds.");
    }

    public async Task PublishRawAsync(string key, byte[] value, int copies = 1)
    {
        using var producer = new ProducerBuilder<string, byte[]>(
            new ProducerConfig { BootstrapServers = KafkaAddress }).Build();
        for (var i = 0; i < copies; i++)
        {
            await producer.ProduceAsync(
                Topics.Transactions,
                new Message<string, byte[]> { Key = key, Value = value },
                TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Reads a topic from the start up to its current end.</summary>
    public List<ConsumeResult<string, byte[]>> ReadTopic(string topic)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = KafkaAddress,
            GroupId = Guid.NewGuid().ToString(),
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnablePartitionEof = true,
        }).Build();
        consumer.Subscribe(topic);

        var messages = new List<ConsumeResult<string, byte[]>>();
        var finished = new HashSet<TopicPartition>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (finished.Count == 0 || finished.Count < consumer.Assignment.Count)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Could not read {topic} within 30 seconds.");
            }

            var message = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (message is { IsPartitionEOF: true })
            {
                finished.Add(message.TopicPartition);
            }
            else if (message is not null)
            {
                messages.Add(message);
            }
        }

        consumer.Close();
        return messages;
    }

    /// <summary>Waits until the dead letter topic has a message with this key.</summary>
    public async Task<ConsumeResult<string, byte[]>> FindDeadLetterAsync(string key)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (ReadTopic(Topics.DeadLetters).Find(m => m.Message.Key == key) is { } message)
            {
                return message;
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"No dead letter with key {key} within 30 seconds.");
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestContext.Current.CancellationToken))!;

    private IHost BuildWorker()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = _postgres.GetConnectionString(),
            ["Kafka:BootstrapServers"] = KafkaAddress,
            ["Rules:BlockedCategories:0"] = "7995",
        });
        builder.Services.AddDecisionWorker(builder.Configuration);

        // The real decider, with a switch to make it fail on purpose.
        builder.Services.AddSingleton<ITransactionDecider>(services =>
            Faults = new FaultyDecider(ActivatorUtilities.CreateInstance<TransactionDecider>(services)));
        return builder.Build();
    }
}

/// <summary>Pretends that the database is away for the next few messages of a card.</summary>
internal sealed class FaultyDecider(ITransactionDecider inner) : ITransactionDecider
{
    private readonly ConcurrentDictionary<string, int> _failures = new();

    public void FailNext(string card, int times) => _failures[card] = times;

    public int FailuresLeft(string card) => _failures.GetValueOrDefault(card);

    public Task<TransactionDecision?> DecideAsync(TransactionMessage payment, CancellationToken ct)
    {
        if (_failures.TryGetValue(payment.CardId, out var left) && left > 0)
        {
            _failures[payment.CardId] = left - 1;
            throw new NpgsqlException("The database is away (test).");
        }

        return inner.DecideAsync(payment, ct);
    }
}
