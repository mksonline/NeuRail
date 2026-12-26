using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Infrastructure.Tests.ApiKeys;

/// <summary>A key's value is handed out only for its hosts and within its limits; refusals are audited without it (R1.51).</summary>
public sealed class ApiKeyUsageTests : IDisposable
{
    private const string Value = "sk-live-0123456789";

    private readonly TestDatabase _database = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 23, 59, 30, TimeSpan.Zero));
    private readonly ApiKeyVault _vault = new(new EphemeralDataProtectionProvider());
    private readonly Guid _workspace;

    public ApiKeyUsageTests() => _workspace = _database.AddWorkspace();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UseAsync_BoundHost_GrantsTheValueAndCountsTheUse()
    {
        AddKey();

        var result = await UseAsync("openai", "api.openai.com");

        Assert.Equal(Value, result.Value);
        Assert.DoesNotContain(Value, result.ToString(), StringComparison.Ordinal);
        await using var db = _database.CreateContext(_workspace);
        var key = await db.ApiKeys.SingleAsync(Token);
        Assert.Equal((1, 1, "2026-12"), (key.MinuteUses, key.MonthUses, key.Month));
    }

    [Theory]
    [InlineData("api.openai.com")]
    [InlineData(null)]
    public async Task UseAsync_KeyWithoutHosts_RefusesAndAuditsWithoutTheValue(string? host)
    {
        AddKey(hosts: null);

        var result = await UseAsync("OpenAI", host);

        Assert.True(result.Exists);
        Assert.Null(result.Value);
        Assert.Contains("isn't bound to any host", result.Message, StringComparison.Ordinal);
        Assert.Contains("Credentials page", result.Recommendation, StringComparison.Ordinal);
        var audit = await SingleAuditAsync();
        Assert.Equal(AuditEventTypes.ApiKeyRefused, audit.Type);
        Assert.Contains("no-hosts", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, audit.Subject, StringComparison.Ordinal);
        await using var db = _database.CreateContext(_workspace);
        Assert.Equal(0, (await db.ApiKeys.SingleAsync(Token)).MonthUses);
    }

    [Fact]
    public async Task UseAsync_UnknownName_IsMissing()
    {
        var result = await UseAsync("Nobody", "api.openai.com");

        Assert.False(result.Exists);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task UseAsync_KeyOfAnotherWorkspace_IsMissing()
    {
        AddKey();
        var other = _database.AddWorkspace("Other");
        await using var db = _database.CreateContext(other);

        var result = await new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time).UseAsync("OpenAI", null, "test.call.token", Token);

        Assert.False(result.Exists);
    }

    [Theory]
    [InlineData("evil.example.org", "may only go to api.openai.com, not to evil.example.org")]
    [InlineData(null, "doesn't say which host")]
    public async Task UseAsync_HostNotBound_RefusesAndAuditsWithoutTheValue(string? host, string message)
    {
        AddKey();

        var result = await UseAsync("OpenAI", host);

        Assert.True(result.Exists);
        Assert.Null(result.Value);
        Assert.Contains(message, result.Message, StringComparison.Ordinal);
        var audit = await SingleAuditAsync();
        Assert.Equal(AuditEventTypes.ApiKeyRefused, audit.Type);
        Assert.Equal(_workspace, audit.WorkspaceId);
        Assert.Contains("OpenAI for test.call.token", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, audit.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UseAsync_PastTheMinuteLimit_RefusesUntilTheNextMinute()
    {
        AddKey(perMinute: 2);

        Assert.NotNull((await UseAsync("OpenAI", "api.openai.com")).Value);
        Assert.NotNull((await UseAsync("OpenAI", "api.openai.com")).Value);
        var third = await UseAsync("OpenAI", "api.openai.com");
        _time.Advance(TimeSpan.FromSeconds(30));
        var nextMinute = await UseAsync("OpenAI", "api.openai.com");

        Assert.Null(third.Value);
        Assert.Contains("limit of 2 uses a minute", third.Message, StringComparison.Ordinal);
        Assert.Equal(Value, nextMinute.Value);
        Assert.Equal(AuditEventTypes.ApiKeyRefused, (await SingleAuditAsync()).Type);
    }

    [Fact]
    public async Task UseAsync_PastTheMonthLimit_RefusesUntilNextMonth()
    {
        AddKey(perMonth: 1);

        Assert.NotNull((await UseAsync("OpenAI", "api.openai.com")).Value);
        _time.Advance(TimeSpan.FromSeconds(10));
        var refused = await UseAsync("OpenAI", "api.openai.com");
        _time.Advance(TimeSpan.FromMinutes(1)); // into January
        var newMonth = await UseAsync("OpenAI", "api.openai.com");

        Assert.Contains("limit of 1 uses this month", refused.Message, StringComparison.Ordinal);
        Assert.Equal(Value, newMonth.Value);
        await using var db = _database.CreateContext(_workspace);
        var key = await db.ApiKeys.SingleAsync(Token);
        Assert.Equal(("2027-01", 1), (key.Month, key.MonthUses));
    }

    [Fact]
    public async Task UseAsync_ManyUsesInAMinute_GrantOnlyTheLimit()
    {
        AddKey(perMinute: 3);

        var results = new List<ApiKeyUseResult>();
        for (var i = 0; i < 6; i++)
        {
            results.Add(await UseAsync("OpenAI", "api.openai.com"));
        }

        Assert.Equal(3, results.Count(result => result.Value is not null));
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task UseForToolAsync_BoundKey_GrantsAndCounts()
    {
        AddKey();

        await using var db = _database.CreateContext(_workspace);
        var result = await new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time).UseForToolAsync("openai", "tool Count.OPENAI_KEY", Token);

        Assert.Equal(Value, result.Value);
        Assert.Equal(1, (await db.ApiKeys.AsNoTracking().SingleAsync(Token)).MonthUses);
    }

    [Fact]
    public async Task UseForToolAsync_KeyWithoutHosts_RefusesAndAudits()
    {
        AddKey(hosts: null);

        await using var db = _database.CreateContext(_workspace);
        var result = await new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time).UseForToolAsync("OpenAI", "tool Count.OPENAI_KEY", Token);

        Assert.Null(result.Value);
        Assert.Contains("isn't bound to any host", result.Message, StringComparison.Ordinal);
        var audit = await SingleAuditAsync();
        Assert.Contains("tool Count.OPENAI_KEY", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, audit.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UseForToolAsync_MonthLimitReached_Refuses()
    {
        AddKey(perMonth: 1);
        await using var db = _database.CreateContext(_workspace);
        var usage = new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time);
        await usage.UseForToolAsync("OpenAI", "tool Count.OPENAI_KEY", Token);

        var second = await usage.UseForToolAsync("OpenAI", "tool Count.OPENAI_KEY", Token);

        Assert.Null(second.Value);
        Assert.Contains("this month", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UseForToolAsync_UnknownKey_IsMissing()
    {
        await using var db = _database.CreateContext(_workspace);

        var result = await new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time).UseForToolAsync("Nope", "tool Count.KEY", Token);

        Assert.False(result.Exists);
    }

    private void AddKey(string? hosts = "api.openai.com", int? perMinute = null, int? perMonth = null)
    {
        using var db = _database.CreateContext(_workspace);
        var now = _time.GetUtcNow().UtcDateTime;
        db.ApiKeys.Add(new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = "OpenAI",
            ProtectedValue = _vault.Protect(Value),
            Hosts = hosts,
            RequestsPerMinute = perMinute,
            RequestsPerMonth = perMonth,
            CreatedAt = now,
            UpdatedAt = now,
            ValueSetAt = now,
        });
        db.SaveChanges();
    }

    private async Task<ApiKeyUseResult> UseAsync(string name, string? host)
    {
        await using var db = _database.CreateContext(_workspace);
        return await new ApiKeyUsage(db, _vault, new AuditLog(db, _time), _time).UseAsync(name, host, "test.call.token", Token);
    }

    private async Task<AuditEvent> SingleAuditAsync()
    {
        await using var db = _database.CreateContext(null);
        return await db.AuditEvents.IgnoreQueryFilters().SingleAsync(Token);
    }
}
