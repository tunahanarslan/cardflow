using System.Text;
using Cardflow.Core;
using Confluent.Kafka;

namespace Cardflow.Worker;

/// <summary>Puts a message the worker cannot use on its own topic, unchanged, with the reason in the headers.</summary>
public sealed class DeadLetterPublisher(IProducer<string, byte[]> producer)
{
    public Task PublishAsync(ConsumeResult<string, byte[]> source, string error, CancellationToken ct) =>
        producer.ProduceAsync(
            Topics.DeadLetters,
            new Message<string, byte[]>
            {
                Key = source.Message.Key,
                Value = source.Message.Value,
                Headers = new Headers
                {
                    { "error", Encoding.UTF8.GetBytes(error) },
                    { "source", Encoding.UTF8.GetBytes($"{source.Topic}/{source.Partition.Value}/{source.Offset.Value}") },
                },
            },
            ct);
}
