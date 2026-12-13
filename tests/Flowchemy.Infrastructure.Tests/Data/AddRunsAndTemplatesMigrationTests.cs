using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Flowchemy.Infrastructure.Tests.Data;

/// <summary>
/// Upgrading to <c>AddRunsAndTemplates</c> (M8) widens the stores that still had the old default of Markdown and text
/// to every type a parser reads, as the owner approved, and leaves the file types a user chose alone.
/// </summary>
public sealed class AddRunsAndTemplatesMigrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public AddRunsAndTemplatesMigrationTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Upgrade_StoresWithTheOldDefault_GetEveryParsedTypeAndOthersStay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new FlowchemyDbContext(new DbContextOptionsBuilder<FlowchemyDbContext>().UseSqlite(_connection).Options, FixedWorkspaceContext.None);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261211223742_AddToolsAndStoreLabels", ct);
        var workspace = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (Id, Name, CreatedAt) VALUES ({workspace}, 'Test', '2026-11-22 10:30:00')", ct);
        await AddStoreAsync(db, workspace, "Old", ".md,.txt", ct);
        await AddStoreAsync(db, workspace, "Chosen", ".md", ct);

        await migrator.MigrateAsync(cancellationToken: ct);

        var stores = await db.DocumentStores.IgnoreQueryFilters().AsNoTracking().OrderBy(store => store.Name).ToListAsync(ct);
        Assert.Equal(["Chosen:.md", "Old:.md,.txt,.pdf,.docx,.pptx,.xlsx,.csv,.tsv"], stores.Select(store => $"{store.Name}:{store.FileTypes}"));
    }

    private static Task<int> AddStoreAsync(FlowchemyDbContext db, Guid workspace, string name, string fileTypes, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO DocumentStores (Id, WorkspaceId, Name, Kind, Folder, IncludeSubfolders, CanAdd, FileTypes, TokenAllowsAdding, CreatedAt, UpdatedAt)
            VALUES ({Guid.NewGuid()}, {workspace}, {name}, 'Uploaded', '', 0, 1, {fileTypes}, 0, '2026-12-01 10:00:00', '2026-12-01 10:00:00')
            """,
            ct);
}
