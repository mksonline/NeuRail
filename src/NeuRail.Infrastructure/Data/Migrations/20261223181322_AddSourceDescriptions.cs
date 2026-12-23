using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSourceDescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SourceDescriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Table = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Object = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    SourceName = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Columns = table.Column<string>(type: "TEXT", nullable: false),
                    ValueTags = table.Column<string>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ReadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    DescribedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ValuesSeenAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UsedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceDescriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SourceDescriptions_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SourceDescriptions_WorkspaceId_Source_Table_Object",
                table: "SourceDescriptions",
                columns: new[] { "WorkspaceId", "Source", "Table", "Object" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SourceDescriptions_WorkspaceId_UsedAt",
                table: "SourceDescriptions",
                columns: new[] { "WorkspaceId", "UsedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SourceDescriptions");
        }
    }
}
