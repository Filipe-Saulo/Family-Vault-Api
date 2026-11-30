using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyVaultApi.Migrations
{
    /// <inheritdoc />
    public partial class AddChargeNeedsCategorySuggestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "needs_category_suggestion",
                table: "charges",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Contas lidas antes de existir a categoria certa: as pendentes sem sugestão passam pela IA uma vez
            migrationBuilder.Sql(
                "UPDATE charges SET needs_category_suggestion = 1 WHERE status = 'PendingReview' AND suggested_category_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "needs_category_suggestion",
                table: "charges");
        }
    }
}
