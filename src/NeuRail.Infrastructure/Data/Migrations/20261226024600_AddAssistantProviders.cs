using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CredentialName",
                table: "Assistants",
                type: "TEXT",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 100);

            migrationBuilder.AddColumn<string>(
                name: "Models",
                table: "Assistants",
                type: "TEXT",
                maxLength: 24000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "Assistants",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Settings",
                table: "Assistants",
                type: "TEXT",
                maxLength: 24000,
                nullable: false,
                defaultValue: "{}");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Models",
                table: "Assistants");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "Assistants");

            migrationBuilder.DropColumn(
                name: "Settings",
                table: "Assistants");

            migrationBuilder.AlterColumn<string>(
                name: "CredentialName",
                table: "Assistants",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 100,
                oldNullable: true);
        }
    }
}
