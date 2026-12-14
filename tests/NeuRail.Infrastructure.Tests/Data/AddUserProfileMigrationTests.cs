using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NeuRail.Infrastructure.Tests.Data;

/// <summary>
/// Upgrading an existing database to <c>AddUserProfile</c> keeps every account and its data, adds the empty profile
/// columns, and marks every email unconfirmed, since nothing ever proved an address before codes existed (DEC-037).
/// </summary>
public sealed class AddUserProfileMigrationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public AddUserProfileMigrationTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task Upgrade_ExistingAccount_KeepsItAndMarksItsEmailUnconfirmed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new NeuRailDbContext(new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite(_connection).Options, FixedWorkspaceContext.None);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261201203430_AddProjectCategory", ct);
        var workspace = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Workspaces (Id, Name, CreatedAt) VALUES ({workspace}, 'Test', '2026-11-22 10:30:00')", ct);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, WorkspaceId)
            VALUES ('user-1', 'ada@neurail.test', 'ADA@NEURAIL.TEST', 'ada@neurail.test', 'ADA@NEURAIL.TEST', 1, 0, 0, 1, 0, {workspace})
            """,
            ct);

        await migrator.MigrateAsync(cancellationToken: ct);

        var user = await db.Users.AsNoTracking().SingleAsync(ct);
        Assert.Equal(("ada@neurail.test", false, null, null), (user.UserName, user.EmailConfirmed, user.FullName, user.DateOfBirth));
        Assert.Empty(await db.AccountCodes.ToListAsync(ct));
    }
}
