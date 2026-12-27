using Cardflow.Core;
using Cardflow.Data;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.EntityFrameworkCore;

namespace Cardflow.Api;

/// <summary>Creates the tables and the Kafka topics when they are missing.</summary>
public sealed class StartupTasks(CardflowDbContext db, IConfiguration configuration)
{
    public async Task RunAsync()
    {
        await db.Database.MigrateAsync();
        await CreateTopicsAsync();
    }

    private async Task CreateTopicsAsync()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig
        {
            BootstrapServers = configuration["Kafka:BootstrapServers"],
        }).Build();

        try
        {
            await admin.CreateTopicsAsync(
            [
                new TopicSpecification { Name = Topics.Transactions, NumPartitions = 3, ReplicationFactor = 1 },
                new TopicSpecification { Name = Topics.DeadLetters, NumPartitions = 1, ReplicationFactor = 1 },
            ]);
        }
        catch (CreateTopicsException e) when (e.Results.All(r =>
            r.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // Normal on every start after the first one.
        }
    }
}
