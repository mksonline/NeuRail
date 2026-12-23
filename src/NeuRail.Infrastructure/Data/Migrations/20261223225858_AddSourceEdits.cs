using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceEdits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RemovedLabels",
                table: "Ontologies",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SourceEdits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Table = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Object = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    SourceName = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Edits = table.Column<string>(type: "TEXT", maxLength: 1048576, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceEdits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SourceEdits_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SourceEdits_WorkspaceId_Source_Table_Object",
                table: "SourceEdits",
                columns: new[] { "WorkspaceId", "Source", "Table", "Object" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SourceEdits");

            migrationBuilder.DropColumn(
                name: "RemovedLabels",
                table: "Ontologies");
        }
    }
}
