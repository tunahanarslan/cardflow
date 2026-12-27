using System.Text.Json;

namespace Cardflow.Core;

/// <summary>What the API publishes to Kafka and the worker reads.</summary>
public sealed record TransactionMessage(
    Guid TransactionId,
    string CardId,
    long AmountCents,
    string MerchantName,
    string MerchantCategory,
    DateTimeOffset CreatedAt)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Without these two a missing field would silently become null or zero.
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>Reads a message, or throws <see cref="UnprocessableMessageException"/> when it can never be processed.</summary>
    public static TransactionMessage Parse(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            throw new UnprocessableMessageException("The message is empty.");
        }

        TransactionMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<TransactionMessage>(bytes, Json);
        }
        catch (JsonException e)
        {
            throw new UnprocessableMessageException($"The message is not a valid transaction: {e.Message}", e);
        }

        if (message is null)
        {
            throw new UnprocessableMessageException("The message is empty.");
        }

        if (message.AmountCents <= 0)
        {
            throw new UnprocessableMessageException("The amount must be greater than zero.");
        }

        // PostgreSQL stores UTC. A producer that sends another offset means the same moment.
        return message with { CreatedAt = message.CreatedAt.ToUniversalTime() };
    }
}

/// <summary>Trying again will not help. The message belongs on the dead letter topic.</summary>
public sealed class UnprocessableMessageException(string message, Exception? inner = null) : Exception(message, inner);
