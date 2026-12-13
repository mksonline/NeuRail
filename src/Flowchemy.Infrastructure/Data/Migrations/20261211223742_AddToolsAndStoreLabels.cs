using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flowchemy.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddToolsAndStoreLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Sensitivity",
                table: "DocumentStores",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Internal");

            migrationBuilder.AddColumn<bool>(
                name: "IsAdministrator",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Every account so far is a setup account, the administrator of its own server (DEC-033).
            migrationBuilder.Sql("UPDATE \"AspNetUsers\" SET \"IsAdministrator\" = 1;");

            migrationBuilder.CreateTable(
                name: "Tools",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE"),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Language = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Script = table.Column<string>(type: "TEXT", maxLength: 100000, nullable: false),
                    Inputs = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Outputs = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    TimeoutSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    AllowNetwork = table.Column<bool>(type: "INTEGER", nullable: false),
                    ScriptHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tools", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Tools_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolConfirmations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ToolId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ScriptHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolConfirmations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ToolConfirmations_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ToolConfirmations_Tools_ToolId",
                        column: x => x.ToolId,
                        principalTable: "Tools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ToolConfirmations_ProjectId_ToolId_ScriptHash",
                table: "ToolConfirmations",
                columns: new[] { "ProjectId", "ToolId", "ScriptHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ToolConfirmations_ToolId",
                table: "ToolConfirmations",
                column: "ToolId");

            migrationBuilder.CreateIndex(
                name: "IX_Tools_WorkspaceId_Name",
                table: "Tools",
                columns: new[] { "WorkspaceId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ToolConfirmations");

            migrationBuilder.DropTable(
                name: "Tools");

            migrationBuilder.DropColumn(
                name: "Sensitivity",
                table: "DocumentStores");

            migrationBuilder.DropColumn(
                name: "IsAdministrator",
                table: "AspNetUsers");
        }
    }
}
