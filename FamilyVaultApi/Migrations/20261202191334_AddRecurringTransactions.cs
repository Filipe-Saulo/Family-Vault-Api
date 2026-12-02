using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyVaultApi.Migrations
{
    /// <inheritdoc />
    public partial class AddRecurringTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "recurring_transaction_id",
                table: "transactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "recurring_transactions",
                columns: table => new
                {
                    recurring_transaction_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    category_id = table.Column<int>(type: "int", nullable: false),
                    transaction_type_id = table.Column<int>(type: "int", nullable: false),
                    description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    amount = table.Column<decimal>(type: "decimal(15,2)", precision: 15, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "char(3)", unicode: false, fixedLength: true, maxLength: 3, nullable: false, defaultValue: "BRL"),
                    day_rule = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    day_value = table.Column<int>(type: "int", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    paused_reason = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    next_occurrence_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: true, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recurring_transactions", x => x.recurring_transaction_id);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_category",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "category_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_type",
                        column: x => x.transaction_type_id,
                        principalTable: "transaction_types",
                        principalColumn: "transaction_type_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_recurring_transactions_user",
                        column: x => x.user_id,
                        principalTable: "tb_user",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "recurring_occurrences",
                columns: table => new
                {
                    recurring_occurrence_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    recurring_transaction_id = table.Column<int>(type: "int", nullable: false),
                    period = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: false),
                    transaction_id = table.Column<int>(type: "int", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recurring_occurrences", x => x.recurring_occurrence_id);
                    table.ForeignKey(
                        name: "fk_recurring_occurrences_recurring",
                        column: x => x.recurring_transaction_id,
                        principalTable: "recurring_transactions",
                        principalColumn: "recurring_transaction_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_recurring_occurrences_transaction",
                        column: x => x.transaction_id,
                        principalTable: "transactions",
                        principalColumn: "transaction_id");
                });

            migrationBuilder.CreateIndex(
                name: "idx_transactions_recurring_id",
                table: "transactions",
                column: "recurring_transaction_id");

            migrationBuilder.CreateIndex(
                name: "idx_recurring_occurrences_transaction_id",
                table: "recurring_occurrences",
                column: "transaction_id");

            migrationBuilder.CreateIndex(
                name: "ux_recurring_occurrences_period",
                table: "recurring_occurrences",
                columns: new[] { "recurring_transaction_id", "period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "idx_recurring_transactions_category_id",
                table: "recurring_transactions",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "idx_recurring_transactions_status_next",
                table: "recurring_transactions",
                columns: new[] { "status", "next_occurrence_date" });

            migrationBuilder.CreateIndex(
                name: "idx_recurring_transactions_type_id",
                table: "recurring_transactions",
                column: "transaction_type_id");

            migrationBuilder.CreateIndex(
                name: "idx_recurring_transactions_user_id",
                table: "recurring_transactions",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_transactions_recurring",
                table: "transactions",
                column: "recurring_transaction_id",
                principalTable: "recurring_transactions",
                principalColumn: "recurring_transaction_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_transactions_recurring",
                table: "transactions");

            migrationBuilder.DropTable(
                name: "recurring_occurrences");

            migrationBuilder.DropTable(
                name: "recurring_transactions");

            migrationBuilder.DropIndex(
                name: "idx_transactions_recurring_id",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "recurring_transaction_id",
                table: "transactions");
        }
    }
}
