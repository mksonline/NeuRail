using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tools;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NeuRail.Infrastructure.Tests.Data;

/// <summary>
/// Upgrading an existing database to <c>AddToolOnlyReads</c> (R7.4): earlier tools count as changing something, and a
/// tool that a project confirmed before is still confirmed, because its hash is the same.
/// </summary>
public sealed class AddToolOnlyReadsMigrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public AddToolOnlyReadsMigrationTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Upgrade_EarlierTool_CountsAsChangingSomethingAndKeepsItsHash()
    {
        var ct = TestContext.Current.CancellationToken;
        var (workspace, id) = (Guid.NewGuid(), Guid.NewGuid());
        // SHA-256 of "Python\nFalse\n{}\nprint(1)", as every version before this one wrote it.
        const string hash = "90E1460F7548C96B68D55578E0A5410ACB89DF1A4631FB968C6DF4B9BBCBBF90";
        var options = new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite(_connection).Options;
        await using (var before = new NeuRailDbContext(options, FixedWorkspaceContext.None))
        {
            var migrations = before.Database.GetMigrations().ToList();
            await before.GetService<IMigrator>().MigrateAsync(migrations[migrations.FindIndex(name => name.EndsWith("_AddToolOnlyReads", StringComparison.Ordinal)) - 1], ct);
            await before.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (Id, Name, CreatedAt) VALUES ({workspace}, 'Test', '2026-11-22 10:30:00')", ct);
            await before.Database.ExecuteSqlAsync(
                $"INSERT INTO Tools (Id, WorkspaceId, Name, Language, Script, Inputs, Outputs, Environment, TimeoutSeconds, AllowNetwork, ScriptHash, CreatedAt, UpdatedAt) VALUES ({id}, {workspace}, 'Count', 'Python', 'print(1)', '[]', '[]', '{{}}', 30, 0, {hash}, '2026-11-22 10:30:00', '2026-11-22 10:30:00')", ct);
        }

        await using var db = new NeuRailDbContext(options, new FixedWorkspaceContext(workspace));
        await db.GetService<IMigrator>().MigrateAsync(cancellationToken: ct);

        var tool = await db.Tools.AsNoTracking().SingleAsync(ct);
        Assert.False(tool.OnlyReads);
        Assert.Equal((hash, hash), (tool.ScriptHash, ToolDeclarations.Hash(tool)));
    }
}
