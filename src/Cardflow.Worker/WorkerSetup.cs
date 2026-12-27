using Cardflow.Core.Rules;
using Cardflow.Data;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;

namespace Cardflow.Worker;

public static class WorkerSetup
{
    public static IServiceCollection AddDecisionWorker(this IServiceCollection services, IConfiguration configuration)
    {
        var bootstrapServers = configuration["Kafka:BootstrapServers"];
        var rules = configuration.GetSection("Rules").Get<RuleOptions>() ?? new RuleOptions();

        services.AddDbContextFactory<CardflowDbContext>(o => o.UseNpgsql(configuration.GetConnectionString("Postgres")));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new DecisionEngine(rules));
        services.AddSingleton<ITransactionDecider, TransactionDecider>();

        services.AddSingleton(new ConsumerConfig
        {
            BootstrapServers = bootstrapServers,
            GroupId = "cardflow-worker",
            AutoOffsetReset = AutoOffsetReset.Earliest,

            // At least once: an offset is stored only after the decision is in the database.
            // The client then commits stored offsets in the background.
            EnableAutoOffsetStore = false,
            EnableAutoCommit = true,
        });
        services.AddSingleton<IProducer<string, byte[]>>(_ => new ProducerBuilder<string, byte[]>(new ProducerConfig
        {
            BootstrapServers = bootstrapServers,
            Acks = Acks.All,
            EnableIdempotence = true,
        }).Build());
        services.AddSingleton<DeadLetterPublisher>();
        services.AddHostedService<TransactionConsumer>();
        return services;
    }
}
