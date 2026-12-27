using System.ComponentModel.DataAnnotations;
using Cardflow.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Cardflow.Api;

public static class TransactionEndpoints
{
    public static void MapTransactionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/transactions");
        group.MapPost("/", CreateAsync);
        group.MapGet("/", ListAsync);
        group.MapGet("/{id:guid}", GetAsync).WithName("GetTransaction");
    }

    private static async Task<IResult> CreateAsync(
        [FromHeader(Name = "Idempotency-Key"), StringLength(64, MinimumLength = 8)] string? idempotencyKey,
        CreateTransactionRequest request,
        TransactionIntake intake,
        HttpResponse response,
        CancellationToken ct)
    {
        // The built in validation skips parameters that are null, so a missing header needs its own check.
        if (idempotencyKey is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["Every payment needs an Idempotency-Key header of 8 to 64 characters."],
            });
        }

        IntakeResult result;
        try
        {
            result = await intake.SubmitAsync(idempotencyKey, request, ct);
        }
        catch (PublishFailedException)
        {
            ApiMetrics.CountReceived("publish_failed");
            response.Headers.RetryAfter = "1";
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The payment could not be queued.",
                detail: "Send the same request again with the same Idempotency-Key. It will not be charged twice.");
        }

        switch (result.Outcome)
        {
            case IntakeOutcome.Accepted:
                ApiMetrics.CountReceived("accepted");
                return Results.AcceptedAtRoute(
                    "GetTransaction",
                    new { id = result.Transaction!.Id },
                    TransactionResponse.From(result.Transaction));

            case IntakeOutcome.Replayed:
                ApiMetrics.CountReceived("replayed");
                response.Headers["Idempotency-Replayed"] = "true";
                return Results.Ok(TransactionResponse.From(result.Transaction!));

            case IntakeOutcome.KeyReused:
                ApiMetrics.CountReceived("rejected");
                return Results.Problem(
                    statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "This Idempotency-Key was already used for a different payment.");

            default:
                ApiMetrics.CountReceived("rejected");
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["cardId"] = [$"There is no card {request.CardId}."],
                });
        }
    }

    private static async Task<IResult> ListAsync(
        CardflowDbContext db,
        CancellationToken ct,
        [AllowedValues(null, TransactionStatus.Pending, TransactionStatus.Approved, TransactionStatus.Declined)] string? status = null,
        string? reason = null,
        string? cardId = null,
        [Range(1, 100_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20)
    {
        var query = db.Transactions.AsNoTracking();

        query = status switch
        {
            TransactionStatus.Pending => query.Where(t => t.Decision == null),
            TransactionStatus.Approved => query.Where(t => t.Decision!.Approved),
            TransactionStatus.Declined => query.Where(t => t.Decision != null && !t.Decision.Approved),
            _ => query,
        };
        if (!string.IsNullOrEmpty(reason))
        {
            query = query.Where(t => t.Decision!.Reason == reason);
        }

        if (!string.IsNullOrEmpty(cardId))
        {
            query = query.Where(t => t.CardId == cardId);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .Include(t => t.Card)
            .Include(t => t.Decision)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Results.Ok(new TransactionPage(rows.ConvertAll(TransactionResponse.From), total, page, pageSize));
    }

    private static async Task<IResult> GetAsync(Guid id, CardflowDbContext db, CancellationToken ct)
    {
        var transaction = await db.Transactions.AsNoTracking()
            .Include(t => t.Card)
            .Include(t => t.Decision)
            .SingleOrDefaultAsync(t => t.Id == id, ct);

        return transaction is null ? Results.NotFound() : Results.Ok(TransactionResponse.From(transaction));
    }
}
