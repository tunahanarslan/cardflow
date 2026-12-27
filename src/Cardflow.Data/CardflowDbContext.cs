using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cardflow.Data;

public sealed class CardflowDbContext(DbContextOptions<CardflowDbContext> options) : DbContext(options)
{
    public const string IdempotencyKeyIndex = "ux_transactions_idempotency_key";

    public DbSet<Card> Cards => Set<Card>();
    public DbSet<CardTransaction> Transactions => Set<CardTransaction>();
    public DbSet<TransactionDecision> Decisions => Set<TransactionDecision>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Card>(e =>
        {
            e.ToTable("cards");
            e.Property(c => c.Id).HasMaxLength(20);
            e.Property(c => c.MaskedNumber).HasMaxLength(20);
        });

        model.Entity<CardTransaction>(e =>
        {
            e.ToTable("transactions", t => t.HasCheckConstraint("ck_transactions_amount", "amount_cents > 0"));
            e.Property(t => t.Id).ValueGeneratedNever();
            e.Property(t => t.IdempotencyKey).HasMaxLength(64);
            e.Property(t => t.MerchantName).HasMaxLength(100);
            e.Property(t => t.MerchantCategory).HasMaxLength(4);
            e.HasIndex(t => t.IdempotencyKey).IsUnique().HasDatabaseName(IdempotencyKeyIndex);
            e.HasIndex(t => new { t.CardId, t.CreatedAt }).HasDatabaseName("ix_transactions_card_created");
            e.HasIndex(t => new { t.CreatedAt, t.Id }).HasDatabaseName("ix_transactions_created");
            e.HasOne(t => t.Card).WithMany().HasForeignKey(t => t.CardId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<TransactionDecision>(e =>
        {
            e.ToTable("decisions", t => t.HasCheckConstraint("ck_decisions_reason", "approved = (reason IS NULL)"));

            // The transaction id is the primary key, so the database itself refuses a second decision.
            e.HasKey(d => d.TransactionId);
            e.Property(d => d.Reason).HasMaxLength(40);
            e.HasOne<CardTransaction>().WithOne(t => t.Decision)
                .HasForeignKey<TransactionDecision>(d => d.TransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        foreach (var property in model.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
        {
            property.SetColumnName(JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name));
        }
    }
}

/// <summary>Lets "dotnet ef" build the model without starting the API. It never connects.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<CardflowDbContext>
{
    public CardflowDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CardflowDbContext>().UseNpgsql("Host=unused").Options);
}
