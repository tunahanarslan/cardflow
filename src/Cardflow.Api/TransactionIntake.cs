using Cardflow.Core;
using Cardflow.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Cardflow.Api;

public enum IntakeOutcome
{
    /// <summary>A new transaction was stored and published.</summary>
    Accepted,

    /// <summary>This idempotency key was seen before with the same body. Nothing new was created.</summary>
    Replayed,

    /// <summary>This idempotency key was seen before with another body.</summary>
    KeyReused,

    UnknownCard,
}

public sealed record IntakeResult(IntakeOutcome Outcome, CardTransaction? Transaction = null);

/// <summary>Stores a payment once per idempotency key and hands it to Kafka.</summary>
public sealed class TransactionIntake(CardflowDbContext db, ITransactionPublisher publisher, TimeProvider clock)
{
    public async Task<IntakeResult> SubmitAsync(string idempotencyKey, CreateTransactionRequest request, CancellationToken ct)
    {
        if (await FindAsync(idempotencyKey, ct) is { } known)
        {
            return await ReplayAsync(known, request);
        }

        var card = await db.Cards.SingleOrDefaultAsync(c => c.Id == request.CardId, ct);
        if (card is null)
        {
            return new IntakeResult(IntakeOutcome.UnknownCard);
        }

        var transaction = new CardTransaction
        {
            Id = Guid.CreateVersion7(),
            IdempotencyKey = idempotencyKey,
            CardId = card.Id,
            Card = card,
            AmountCents = request.AmountCents,
            MerchantName = request.MerchantName,
            MerchantCategory = request.MerchantCategory,
            CreatedAt = Now(),
        };
        db.Transactions.Add(transaction);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: CardflowDbContext.IdempotencyKeyIndex,
        })
        {
            // Two requests with the same key ran at the same time and the other one was first.
            db.ChangeTracker.Clear();
            var winner = await FindAsync(idempotencyKey, ct);
            return await ReplayAsync(winner!, request);
        }

        await publisher.PublishAsync(ToMessage(transaction));
        return new IntakeResult(IntakeOutcome.Accepted, transaction);
    }

    private async Task<IntakeResult> ReplayAsync(CardTransaction known, CreateTransactionRequest request)
    {
        var sameBody = known.CardId == request.CardId
            && known.AmountCents == request.AmountCents
            && known.MerchantName == request.MerchantName
            && known.MerchantCategory == request.MerchantCategory;
        if (!sameBody)
        {
            return new IntakeResult(IntakeOutcome.KeyReused);
        }

        // Still no decision: the first try may have failed between the database and Kafka.
        // Publishing again is safe because the worker decides each transaction only once.
        if (known.Decision is null)
        {
            await publisher.PublishAsync(ToMessage(known));
        }

        return new IntakeResult(IntakeOutcome.Replayed, known);
    }

    private Task<CardTransaction?> FindAsync(string idempotencyKey, CancellationToken ct) =>
        db.Transactions.AsNoTracking()
            .Include(t => t.Card)
            .Include(t => t.Decision)
            .SingleOrDefaultAsync(t => t.IdempotencyKey == idempotencyKey, ct);

    /// <summary>PostgreSQL keeps microseconds. Cutting the rest here keeps the row and the message equal.</summary>
    private DateTimeOffset Now()
    {
        var now = clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    private static TransactionMessage ToMessage(CardTransaction t) =>
        new(t.Id, t.CardId, t.AmountCents, t.MerchantName, t.MerchantCategory, t.CreatedAt);
}
