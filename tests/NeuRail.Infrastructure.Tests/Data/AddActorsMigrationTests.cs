using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NeuRail.Infrastructure.Tests.Data;

/// <summary>
/// Upgrading an existing database to <c>AddActorsAndAuditDetails</c> (R4.9) keeps every project and audit row; the new
/// actor columns are empty on earlier rows, which the app shows as "unknown".
/// </summary>
public sealed class AddActorsMigrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public AddActorsMigrationTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Upgrade_EarlierRows_AreKeptWithNoActor()
    {
        var ct = TestContext.Current.CancellationToken;
        var workspace = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite(_connection).Options;
        await using (var before = new NeuRailDbContext(options, FixedWorkspaceContext.None))
        {
            await before.GetService<IMigrator>().MigrateAsync("20261220001333_AddArtifacts", ct);
            await before.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (Id, Name, CreatedAt) VALUES ({workspace}, 'Test', '2026-11-22 10:30:00')", ct);
            await before.Database.ExecuteSqlAsync(
                $"INSERT INTO Projects (Id, WorkspaceId, Name, CreatedAt, UpdatedAt) VALUES ({Guid.NewGuid()}, {workspace}, 'Hello World', '2026-11-22 10:30:00', '2026-11-22 10:30:00')", ct);
            await before.Database.ExecuteSqlAsync(
                $"INSERT INTO AuditEvents (OccurredAt, Type, UserId, WorkspaceId, Subject) VALUES ('2026-11-22 10:30:00', 'project.exported', 'user-1', {workspace}, 'Hello World')", ct);
        }

        await using var db = new NeuRailDbContext(options, new FixedWorkspaceContext(workspace));
        await db.GetService<IMigrator>().MigrateAsync(cancellationToken: ct);

        var project = await db.Projects.AsNoTracking().SingleAsync(ct);
        Assert.Equal(("Hello World", null, null), (project.Name, project.CreatedBy, project.UpdatedBy));
        var audit = await db.AuditEvents.AsNoTracking().SingleAsync(ct);
        Assert.Equal(("project.exported", "user-1", "Hello World", null), (audit.Type, audit.UserId, audit.Subject, audit.Details));
    }
}
