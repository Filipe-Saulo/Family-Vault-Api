using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyVaultApi.Migrations
{
    /// <inheritdoc />
    public partial class AddChargeSuggestedNewCategoryName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "suggested_new_category_name_en",
                table: "charges",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "suggested_new_category_name_pt",
                table: "charges",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            // Toda conta pendente tem sugestão agora (id ou nome novo): as sem nenhuma das duas passam pela IA uma vez, só pelo texto
            migrationBuilder.Sql(
                "UPDATE charges SET needs_category_suggestion = 1 WHERE status = 'PendingReview' AND suggested_category_id IS NULL AND suggested_new_category_name_pt IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "suggested_new_category_name_en",
                table: "charges");

            migrationBuilder.DropColumn(
                name: "suggested_new_category_name_pt",
                table: "charges");
        }
    }
}
