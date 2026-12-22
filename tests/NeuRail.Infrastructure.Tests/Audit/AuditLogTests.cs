using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Tests.Audit;

public sealed class AuditLogTests : IDisposable
{
    private readonly TestDatabase _database = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WriteAsync_Entry_IsSavedWithTheTime()
    {
        var workspace = _database.AddWorkspace();
        await using var db = _database.CreateContext(workspace);

        await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(
            new AuditEntry(AuditEventTypes.CredentialCreated, "user-1", workspace, "Local Ollama"), Token);

        var saved = await db.AuditEvents.SingleAsync(Token);
        Assert.Equal(
            (AuditEventTypes.CredentialCreated, "user-1", (Guid?)workspace, "Local Ollama"),
            (saved.Type, saved.UserId, saved.WorkspaceId, saved.Subject));
        Assert.Equal(FixedTimeProvider.Default.GetUtcNow().UtcDateTime, saved.OccurredAt);
    }

    [Fact]
    public async Task WriteAsync_SignInFailure_IsSavedWithoutAClientAddress()
    {
        // Owner decision 2026-12-22: no audit row keeps a client address, not even a sign-in row, and the migrations
        // drop the column that held the ones stored before.
        await using var db = _database.CreateContext(null);

        await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(new AuditEntry(AuditEventTypes.SignInFailed, Subject: "unknown account"), Token);

        Assert.Equal(AuditEventTypes.SignInFailed, (await db.AuditEvents.SingleAsync(Token)).Type);
        var properties = db.Model.FindEntityType(typeof(AuditEvent))!.GetProperties().Select(property => property.Name);
        Assert.DoesNotContain(properties, name => name.Contains("Address", StringComparison.OrdinalIgnoreCase));
        var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('AuditEvents')").ToListAsync(Token);
        Assert.Contains("Subject", columns);
        Assert.DoesNotContain("IpAddress", columns);
    }

    [Fact]
    public async Task WriteAsync_WithoutAWorkspace_IsSavedToo()
    {
        await using var db = _database.CreateContext(null);

        await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(new AuditEntry(AuditEventTypes.SignInFailed, Subject: "someone@example.com"), Token);

        Assert.Equal(AuditEventTypes.SignInFailed, (await db.AuditEvents.SingleAsync(Token)).Type);
    }

    [Theory]
    [InlineData(AuditEvent.MaxSubjectLength, AuditEvent.MaxSubjectLength)]
    [InlineData(AuditEvent.MaxSubjectLength + 1, AuditEvent.MaxSubjectLength)]
    [InlineData(100_000, AuditEvent.MaxSubjectLength)]
    public async Task WriteAsync_LongSubject_IsCut(int length, int expected)
    {
        await using var db = _database.CreateContext(null);

        await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(new AuditEntry(AuditEventTypes.SignInFailed, Subject: new string('x', length)), Token);

        Assert.Equal(expected, (await db.AuditEvents.SingleAsync(Token)).Subject!.Length);
    }

    [Fact]
    public async Task WriteAsync_NullEntry_Throws()
    {
        await using var db = _database.CreateContext(null);

        await Assert.ThrowsAsync<ArgumentNullException>(() => new AuditLog(db, FixedTimeProvider.Default).WriteAsync(null!, Token));
    }

    [Fact]
    public async Task WriteAsync_Details_AreSavedAsJson()
    {
        // R4.10: ids, hashes, counts and statuses beside the subject.
        var workspace = _database.AddWorkspace();
        await using var db = _database.CreateContext(workspace);

        await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(
            new AuditEntry(AuditEventTypes.RunFinished, "user-1", workspace, "project/main")
            {
                Details = new Dictionary<string, object?> { ["status"] = "Succeeded", ["steps"] = 4, ["target"] = null },
            },
            Token);

        Assert.Equal("{\"status\":\"Succeeded\",\"steps\":4,\"target\":null}", (await db.AuditEvents.SingleAsync(Token)).Details);
    }

    [Fact]
    public async Task WriteAsync_DetailsTooLongOrEmpty_AreLeftOutAndTheEventIsStillRecorded()
    {
        var workspace = _database.AddWorkspace();
        await using var db = _database.CreateContext(workspace);
        var log = new AuditLog(db, FixedTimeProvider.Default);

        await log.WriteAsync(new AuditEntry(AuditEventTypes.RunStarted, "user-1", workspace) { Details = new Dictionary<string, object?> { ["note"] = new string('x', AuditEvent.MaxDetailsLength) } }, Token);
        await log.WriteAsync(new AuditEntry(AuditEventTypes.RunStarted, "user-1", workspace) { Details = new Dictionary<string, object?>() }, Token);

        Assert.Equal([null, null], await db.AuditEvents.Select(row => row.Details).ToListAsync(Token));
    }

    [Fact]
    public async Task AuditEvents_OfAnotherWorkspace_AreNotRead()
    {
        // Audit rows have the workspace filter of every other table (M15).
        var mine = _database.AddWorkspace();
        var theirs = _database.AddWorkspace();
        await using (var db = _database.CreateContext(theirs))
        {
            await new AuditLog(db, FixedTimeProvider.Default).WriteAsync(new AuditEntry(AuditEventTypes.RunStarted, "user-2", theirs, "theirs"), Token);
        }

        await using var own = _database.CreateContext(mine);
        await new AuditLog(own, FixedTimeProvider.Default).WriteAsync(new AuditEntry(AuditEventTypes.RunStarted, "user-1", mine, "mine"), Token);

        Assert.Equal(["mine"], await own.AuditEvents.Select(row => row.Subject).ToListAsync(Token));
        Assert.Equal(2, await own.AuditEvents.IgnoreQueryFilters().CountAsync(Token));
    }

    public void Dispose() => _database.Dispose();
}
