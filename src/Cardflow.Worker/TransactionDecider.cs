using System.Data;
using Cardflow.Core;
using Cardflow.Core.Rules;
using Cardflow.Data;
using Microsoft.EntityFrameworkCore;

namespace Cardflow.Worker;

public interface ITransactionDecider
{
    /// <summary>Returns the new decision, or null when this transaction was already decided.</summary>
    Task<TransactionDecision?> DecideAsync(TransactionMessage payment, CancellationToken ct);
}

public sealed class TransactionDecider(
    IDbContextFactory<CardflowDbContext> contexts,
    DecisionEngine engine,
    TimeProvider clock) : ITransactionDecider
{
    public async Task<TransactionDecision?> DecideAsync(TransactionMessage payment, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // One payment per card at a time. The partition key already gives this order, but for a moment
        // after a rebalance two workers can hold messages of the same card.
        var cards = await db.Cards
            .FromSql($"SELECT * FROM cards WHERE id = {payment.CardId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(ct);
        var card = cards.SingleOrDefault()
            ?? throw new UnprocessableMessageException($"There is no card {payment.CardId}.");

        var stored = await db.Transactions
            .Where(t => t.Id == payment.TransactionId && t.CardId == payment.CardId)
            .Select(t => new { HasDecision = t.Decision != null })
            .SingleOrDefaultAsync(ct)
            ?? throw new UnprocessableMessageException($"There is no transaction {payment.TransactionId} for card {payment.CardId}.");
        if (stored.HasDecision)
        {
            return null;
        }

        var history = await LoadHistoryAsync(db, card, payment, ct);
        var result = engine.Decide(payment, history);

        var decision = new TransactionDecision
        {
            TransactionId = payment.TransactionId,
            Approved = result.Approved,
            Reason = result.Reason,
            Detail = result.Detail,
            DecidedAt = clock.GetUtcNow(),
        };
        db.Decisions.Add(decision);
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return decision;
    }

    private async Task<CardHistory> LoadHistoryAsync(
        CardflowDbContext db, Card card, TransactionMessage payment, CancellationToken ct)
    {
        var others = db.Transactions.Where(t => t.CardId == card.Id && t.Id != payment.TransactionId);

        var windowStart = payment.CreatedAt - engine.HistoryWindow;
        var recent = await others
            .Where(t => t.CreatedAt > windowStart && t.CreatedAt <= payment.CreatedAt)
            .Select(t => new PreviousAttempt(
                t.AmountCents, t.MerchantName, t.CreatedAt, t.Decision != null && t.Decision.Approved))
            .ToListAsync(ct);

        // The daily limit counts one UTC day.
        var dayStart = new DateTimeOffset(payment.CreatedAt.UtcDateTime.Date, TimeSpan.Zero);
        var dayEnd = dayStart.AddDays(1);
        var approvedToday = await others
            .Where(t => t.CreatedAt >= dayStart && t.CreatedAt < dayEnd && t.Decision!.Approved)
            .SumAsync(t => t.AmountCents, ct);

        return new CardHistory(card.DailyLimitCents, approvedToday, recent);
    }
}
