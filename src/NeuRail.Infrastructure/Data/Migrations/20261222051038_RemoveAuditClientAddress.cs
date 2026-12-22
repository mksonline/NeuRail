using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeuRail.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveAuditClientAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IpAddress",
                table: "AuditEvents");

            // DEC-127: the stored addresses must be gone, not only unreadable. Dropping the column rebuilds the table, but
            // SQLite keeps the old pages in the file until it is compacted; VACUUM can't run inside a transaction.
            migrationBuilder.Sql("VACUUM;", suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IpAddress",
                table: "AuditEvents",
                type: "TEXT",
                nullable: true);
        }
    }
}
