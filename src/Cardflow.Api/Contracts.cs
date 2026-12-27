using System.ComponentModel.DataAnnotations;
using Cardflow.Data;

namespace Cardflow.Api;

public sealed record CreateTransactionRequest(
    [Required, StringLength(20)] string CardId,
    [Range(1, 100_000_00, ErrorMessage = "The amount must be between 1 and 10000000 cents.")] long AmountCents,
    [Required, StringLength(100)] string MerchantName,
    [Required, RegularExpression("^[0-9]{4}$", ErrorMessage = "The merchant category must be four digits.")] string MerchantCategory);

public static class TransactionStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Declined = "declined";
}

public sealed record DecisionResponse(string? Reason, string Detail, DateTimeOffset DecidedAt);

public sealed record TransactionResponse(
    Guid Id,
    string CardId,
    string MaskedNumber,
    long AmountCents,
    string MerchantName,
    string MerchantCategory,
    DateTimeOffset CreatedAt,
    string Status,
    DecisionResponse? Decision)
{
    public static TransactionResponse From(CardTransaction t) => new(
        t.Id,
        t.CardId,
        t.Card!.MaskedNumber,
        t.AmountCents,
        t.MerchantName,
        t.MerchantCategory,
        t.CreatedAt,
        t.Decision switch
        {
            null => TransactionStatus.Pending,
            { Approved: true } => TransactionStatus.Approved,
            _ => TransactionStatus.Declined,
        },
        t.Decision is { } d ? new DecisionResponse(d.Reason, d.Detail, d.DecidedAt) : null);
}

public sealed record TransactionPage(IReadOnlyList<TransactionResponse> Items, int Total, int Page, int PageSize);
