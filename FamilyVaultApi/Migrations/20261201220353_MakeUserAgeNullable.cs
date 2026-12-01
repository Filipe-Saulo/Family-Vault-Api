using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyVaultApi.Migrations
{
    /// <inheritdoc />
    public partial class MakeUserAgeNullable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "age",
                table: "tb_user",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            // Contas criadas pelo Google receberam 0 por falta da idade: voltam a vazio para o app pedir
            migrationBuilder.Sql(
                "UPDATE tb_user SET age = NULL WHERE age = 0 AND user_id IN " +
                "(SELECT UserId FROM tb_user_logins WHERE LoginProvider = 'Google')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE tb_user SET age = 0 WHERE age IS NULL");

            migrationBuilder.AlterColumn<int>(
                name: "age",
                table: "tb_user",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
