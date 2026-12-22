using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOntologyLayout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Layout",
                table: "Ontologies",
                type: "TEXT",
                maxLength: 65536,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Layout",
                table: "Ontologies");
        }
    }
}
