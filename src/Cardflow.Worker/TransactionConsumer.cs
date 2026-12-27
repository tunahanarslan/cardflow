using Cardflow.Core;
using Confluent.Kafka;
using Npgsql;

namespace Cardflow.Worker;

/// <summary>
/// Reads payments from Kafka one by one. A message can end in three ways:
/// it is decided (or was decided before), it goes to the dead letter topic, or it is read again later
/// because the database or Kafka had a problem.
/// </summary>
public sealed class TransactionConsumer(
    ConsumerConfig config,
    ITransactionDecider decider,
    DeadLetterPublisher deadLetters,
    ILogger<TransactionConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan PollTime = TimeSpan.FromMilliseconds(500);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(config)
            .SetErrorHandler((_, e) => logger.LogWarning("Kafka: {Reason}", e.Reason))
            .SetPartitionsRevokedHandler((_, partitions) =>
                partitions.ForEach(p => WorkerMetrics.ForgetLag(p.Partition.Value)))
            .Build();
        consumer.Subscribe(Topics.Transactions);

        var failuresInARow = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var message = Poll(consumer);
                if (message is not null)
                {
                    try
                    {
                        await HandleAsync(message, stoppingToken);
                        IgnoreLostPartition(() => consumer.StoreOffset(message));
                        failuresInARow = 0;
                    }
                    catch (Exception e) when (IsInfrastructureProblem(e))
                    {
                        // The message is fine, so it must not be skipped. Go back to it and wait a little.
                        // The loop keeps polling, so Kafka does not think this worker is dead.
                        failuresInARow++;
                        WorkerMetrics.CountMessage("retried");
                        logger.LogWarning(e, "Could not process {Position}, trying again", message.TopicPartitionOffset);
                        IgnoreLostPartition(() => consumer.Seek(message.TopicPartitionOffset));
                        await Task.Delay(Backoff(failuresInARow), stoppingToken);
                    }
                }

                ReportLag(consumer);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            // Commits the stored offsets and leaves the group, so another worker takes over at once.
            consumer.Close();
        }
    }

    private async Task HandleAsync(ConsumeResult<string, byte[]> message, CancellationToken ct)
    {
        using var timer = WorkerMetrics.MeasureProcessing();
        try
        {
            var payment = TransactionMessage.Parse(message.Message.Value);
            var decision = await decider.DecideAsync(payment, ct);
            if (decision is null)
            {
                WorkerMetrics.CountMessage("already_decided");
                return;
            }

            WorkerMetrics.CountMessage("decided");
            WorkerMetrics.CountDecision(decision, payment.CreatedAt);
        }
        catch (Exception e) when (e is not OperationCanceledException && !IsInfrastructureProblem(e))
        {
            // Bad data, or a bug that would fail the same way every time. Move it aside
            // so it does not block the other payments in this partition.
            logger.LogError(e, "Moving {Position} to {Topic}", message.TopicPartitionOffset, Topics.DeadLetters);
            await deadLetters.PublishAsync(message, e.Message, ct);
            WorkerMetrics.CountMessage("dead_lettered");
        }
    }

    private ConsumeResult<string, byte[]>? Poll(IConsumer<string, byte[]> consumer)
    {
        try
        {
            return consumer.Consume(PollTime);
        }
        catch (ConsumeException e) when (!e.Error.IsFatal)
        {
            logger.LogWarning("Could not read from Kafka: {Reason}", e.Error.Reason);
            return null;
        }
    }

    /// <summary>True when the database or Kafka failed, false when the message itself is the problem.</summary>
    private static bool IsInfrastructureProblem(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                // Class 22 is bad data and class 23 a broken constraint. Those will not go away.
                case PostgresException postgres:
                    return !postgres.SqlState.StartsWith("22", StringComparison.Ordinal)
                        && !postgres.SqlState.StartsWith("23", StringComparison.Ordinal);
                case NpgsqlException or KafkaException or TimeoutException:
                    return true;
            }
        }

        return false;
    }

    private static TimeSpan Backoff(int failuresInARow) =>
        TimeSpan.FromSeconds(Math.Min(10, 0.25 * Math.Pow(2, failuresInARow - 1)));

    /// <summary>
    /// After a rebalance the partition can belong to another worker. That worker will read the message again
    /// and see that it is already decided, so there is nothing to do here.
    /// </summary>
    private void IgnoreLostPartition(Action action)
    {
        try
        {
            action();
        }
        catch (KafkaException e) when (e.Error.Code == ErrorCode.Local_State)
        {
            logger.LogInformation("The partition moved to another worker");
        }
    }

    private static void ReportLag(IConsumer<string, byte[]> consumer)
    {
        foreach (var partition in consumer.Assignment)
        {
            var newest = consumer.GetWatermarkOffsets(partition).High;
            var position = consumer.Position(partition);
            if (newest != Offset.Unset && position != Offset.Unset)
            {
                WorkerMetrics.SetLag(partition.Partition.Value, Math.Max(0, newest.Value - position.Value));
            }
        }
    }
}
