using Cardflow.Core;
using Confluent.Kafka;

namespace Cardflow.Api;

public interface ITransactionPublisher
{
    /// <summary>Returns when Kafka has stored the message, or throws <see cref="PublishFailedException"/>.</summary>
    Task PublishAsync(TransactionMessage message);
}

public sealed class PublishFailedException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class KafkaTransactionPublisher(IProducer<string, byte[]> producer) : ITransactionPublisher
{
    public async Task PublishAsync(TransactionMessage message)
    {
        try
        {
            // The card id is the message key. All payments of one card go to the same partition
            // and are decided one after the other, in the order they arrived.
            await producer.ProduceAsync(
                Topics.Transactions,
                new Message<string, byte[]> { Key = message.CardId, Value = message.ToBytes() });
        }
        catch (ProduceException<string, byte[]> e)
        {
            throw new PublishFailedException(e.Error.Reason, e);
        }
    }
}
