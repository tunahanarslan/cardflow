using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cardflow.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cards",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    masked_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    daily_limit_cents = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cards", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    card_id = table.Column<string>(type: "character varying(20)", nullable: false),
                    amount_cents = table.Column<long>(type: "bigint", nullable: false),
                    merchant_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    merchant_category = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transactions", x => x.id);
                    table.CheckConstraint("ck_transactions_amount", "amount_cents > 0");
                    table.ForeignKey(
                        name: "FK_transactions_cards_card_id",
                        column: x => x.card_id,
                        principalTable: "cards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "decisions",
                columns: table => new
                {
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: false),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    detail = table.Column<string>(type: "text", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_decisions", x => x.transaction_id);
                    table.CheckConstraint("ck_decisions_reason", "approved = (reason IS NULL)");
                    table.ForeignKey(
                        name: "FK_decisions_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalTable: "transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_card_created",
                table: "transactions",
                columns: new[] { "card_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_created",
                table: "transactions",
                columns: new[] { "created_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_transactions_idempotency_key",
                table: "transactions",
                column: "idempotency_key",
                unique: true);

            // 2000 invented cards for the demo. There is no full card number anywhere in this project.
            migrationBuilder.Sql(
                """
                INSERT INTO cards (id, masked_number, daily_limit_cents)
                SELECT 'card_' || lpad(n::text, 4, '0'), '**** ' || lpad(n::text, 4, '0'), 100000
                FROM generate_series(1, 2000) AS n;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "decisions");

            migrationBuilder.DropTable(
                name: "transactions");

            migrationBuilder.DropTable(
                name: "cards");
        }
    }
}
