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
            new AuditEntry(AuditEventTypes.CredentialCreated, "user-1", workspace, "Local Ollama", "127.0.0.1"), Token);

        var saved = await db.AuditEvents.SingleAsync(Token);
        Assert.Equal(
            (AuditEventTypes.CredentialCreated, "user-1", (Guid?)workspace, "Local Ollama", "127.0.0.1"),
            (saved.Type, saved.UserId, saved.WorkspaceId, saved.Subject, saved.IpAddress));
        Assert.Equal(FixedTimeProvider.Default.GetUtcNow().UtcDateTime, saved.OccurredAt);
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

    public void Dispose() => _database.Dispose();
}
