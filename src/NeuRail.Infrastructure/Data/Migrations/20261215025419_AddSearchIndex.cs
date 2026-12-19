using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IndexCredential",
                table: "DocumentStores",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IndexModel",
                table: "DocumentStores",
                type: "TEXT",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "IndexedAt",
                table: "DocumentStores",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SearchChunks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WorkspaceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StoreId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Path = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    FileHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                    Location = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    Vector = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SearchChunks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SearchChunks_DocumentStores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "DocumentStores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SearchChunks_StoreId_Path",
                table: "SearchChunks",
                columns: new[] { "StoreId", "Path" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SearchChunks");

            migrationBuilder.DropColumn(
                name: "IndexCredential",
                table: "DocumentStores");

            migrationBuilder.DropColumn(
                name: "IndexModel",
                table: "DocumentStores");

            migrationBuilder.DropColumn(
                name: "IndexedAt",
                table: "DocumentStores");
        }
    }
}
