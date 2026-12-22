using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

public sealed class CredentialServiceTests : IAsyncLifetime
{
    private static readonly AuditActor Actor = new("user-1", "127.0.0.1");

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync(services => services
        .AddSingleton<ICredentialKind, FakeKind>()
        .AddSingleton<ICredentialKind, RequiredSecretKind>());

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task CreateAsync_Echo_IsSavedLocalWithoutSecretsAndAudited()
    {
        var result = await WithServiceAsync(service => service.CreateAsync(Input("Echo", "echo"), Actor, Token));

        var credential = Assert.IsType<CredentialSummary>(result.Credential);
        Assert.Empty(result.Problems);
        Assert.Equal(("Echo", "echo", false, true), (credential.Name, credential.Kind, credential.HasSecret, credential.IsLocal));
        var audit = Assert.Single(await QueryAsync(db => db.AuditEvents.IgnoreQueryFilters().ToListAsync(Token)));
        Assert.Equal((AuditEventTypes.CredentialCreated, "Echo", "user-1", (Guid?)_host.WorkspaceId), (audit.Type, audit.Subject, audit.UserId, audit.WorkspaceId));
    }

    [Fact]
    public async Task CreateAsync_ApiKey_IsStoredEncryptedAndNeverShown()
    {
        var result = await WithServiceAsync(service => service.CreateAsync(
            Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://api.example.com/v1" }, secrets: new() { ["apiKey"] = "sk-secret-123" }),
            Actor,
            Token));

        var credential = result.Credential!;
        Assert.True(credential.HasSecret);
        Assert.False(credential.IsLocal);
        Assert.Equal("https://api.example.com/v1", Assert.Single(credential.Settings).Value);
        var row = await QueryAsync(db => db.Credentials.SingleAsync(Token));
        Assert.DoesNotContain("sk-secret-123", row.Settings + row.ProtectedSecrets, StringComparison.Ordinal);
        Assert.Contains("sk-secret-123", _host.Services.GetRequiredService<CredentialVault>().Unprotect(row.ProtectedSecrets!), StringComparison.Ordinal);
    }

    public static TheoryData<CredentialInput, string, string> InvalidInputs => new()
    {
        { Input(string.Empty, "echo"), "name", "Enter a name of 1 to 100 characters." },
        { Input(new string('x', 101), "echo"), "name", "Enter a name of 1 to 100 characters." },
        { Input("Ollama", "ollama"), "baseUrl", "\"Base URL\" is required." },
        { Input("Ollama", "ollama", settings: new() { ["baseUrl"] = "ftp://nas" }), "baseUrl", "Enter an http or https URL, such as http://localhost:11434." },
        { Input("Ollama", "ollama", settings: new() { ["baseUrl"] = "http://localhost:11434", ["model"] = "x" }), "model", "Ollama has no setting \"model\"." },
        { Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1", ["apiKey"] = "sk" }), "apiKey", "OpenAI-compatible has no setting \"apiKey\"." },
        { Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1" }, secrets: new() { ["password"] = "p" }), "password", "OpenAI-compatible has no secret \"password\"." },
    };

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public async Task CreateAsync_InvalidInput_ReportsTheField(CredentialInput input, string field, string message)
    {
        var result = await WithServiceAsync(service => service.CreateAsync(input, Actor, Token));

        Assert.Null(result.Credential);
        Assert.Contains(new CredentialProblem(field, message), result.Problems);
        Assert.Empty(await QueryAsync(db => db.Credentials.ToListAsync(Token)));
    }

    [Fact]
    public async Task CreateAsync_UnknownKind_ReportsTheKind()
    {
        var result = await WithServiceAsync(service => service.CreateAsync(Input("X", "acme"), Actor, Token));

        Assert.Equal(new CredentialProblem("kind", "There is no credential kind \"acme\"."), Assert.Single(result.Problems));
    }

    [Fact]
    public async Task CreateAsync_NameInUseWithAnotherCase_IsRefused()
    {
        await WithServiceAsync(service => service.CreateAsync(Input("Echo", "echo"), Actor, Token));

        var result = await WithServiceAsync(service => service.CreateAsync(Input("echo", "echo"), Actor, Token));

        Assert.Equal(new CredentialProblem("name", "A credential named \"echo\" already exists."), Assert.Single(result.Problems));
    }

    [Fact]
    public async Task UpdateAsync_SecretLeftOut_KeepsTheStoredOne()
    {
        var id = await CreateHostedAsync("sk-old");

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Hosted (renamed)", "openai-compatible", settings: new() { ["baseUrl"] = " https://x.test/v1 " }), Actor, Token));

        Assert.Equal(("Hosted (renamed)", true), (result!.Credential!.Name, result.Credential.HasSecret));
        Assert.Equal("sk-old", await SecretAsync(id));
        Assert.Equal(AuditEventTypes.CredentialUpdated, (await QueryAsync(db => db.AuditEvents.IgnoreQueryFilters().OrderBy(row => row.Id).ToListAsync(Token)))[^1].Type);
    }

    [Fact]
    public async Task UpdateAsync_BaseUrlChanged_DropsTheStoredSecret()
    {
        var id = await CreateHostedAsync("sk-old");

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://attacker.test/v1" }), Actor, Token));

        Assert.Empty(result!.Problems);
        Assert.False(result.Credential!.HasSecret);
        Assert.Null(await SecretAsync(id));
    }

    [Fact]
    public async Task UpdateAsync_BaseUrlChangedWithNewSecret_StoresTheNewOne()
    {
        var id = await CreateHostedAsync("sk-old");

        await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://y.test/v1" }, secrets: new() { ["apiKey"] = "sk-new" }), Actor, Token));

        Assert.Equal("sk-new", await SecretAsync(id));
    }

    [Fact]
    public async Task UpdateAsync_DestinationChangedRequiredSecretMissing_AsksForItAgainAndKeepsTheOld()
    {
        var id = (await WithServiceAsync(service => service.CreateAsync(
            Input("Remote", RequiredSecretKind.KindId, settings: new() { ["endpoint"] = "https://a.test" }, secrets: new() { ["token"] = "t-old" }),
            Actor,
            Token))).Credential!.Id;

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Remote", RequiredSecretKind.KindId, settings: new() { ["endpoint"] = "https://b.test" }), Actor, Token));

        var problem = Assert.Single(result!.Problems);
        Assert.Equal("token", problem.Field);
        Assert.StartsWith("Enter \"Token\" again", problem.Message, StringComparison.Ordinal);
        Assert.Equal("token=t-old", (await WithServiceAsync(service => service.TestAsync(id, Token)))!.Message);
    }

    [Fact]
    public async Task UpdateAsync_SettingThatKeepsSecretsChanged_KeepsTheStoredSecret()
    {
        var id = (await WithServiceAsync(service => service.CreateAsync(
            Input("Remote", RequiredSecretKind.KindId, settings: new() { ["endpoint"] = "https://a.test", ["label"] = "one" }, secrets: new() { ["token"] = "t-old" }),
            Actor,
            Token))).Credential!.Id;

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Remote", RequiredSecretKind.KindId, settings: new() { ["endpoint"] = "https://a.test", ["label"] = "two" }), Actor, Token));

        Assert.Empty(result!.Problems);
        Assert.Equal("token=t-old", (await WithServiceAsync(service => service.TestAsync(id, Token)))!.Message);
    }

    [Fact]
    public async Task CreateAsync_ValueTooLong_ReportsTheField()
    {
        var tooLong = new string('x', CredentialService.MaxValueLength + 1);

        var result = await WithServiceAsync(service => service.CreateAsync(
            Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/" + tooLong }, secrets: new() { ["apiKey"] = tooLong }),
            Actor,
            Token));

        Assert.Null(result.Credential);
        Assert.Contains(new CredentialProblem("baseUrl", "Enter at most 4000 characters."), result.Problems);
        Assert.Contains(new CredentialProblem("apiKey", "Enter at most 4000 characters."), result.Problems);
    }

    [Fact]
    public async Task CreateAsync_ValueAtTheLimit_IsSaved()
    {
        var result = await WithServiceAsync(service => service.CreateAsync(
            Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1" }, secrets: new() { ["apiKey"] = new string('k', CredentialService.MaxValueLength) }),
            Actor,
            Token));

        Assert.Empty(result.Problems);
    }

    [Fact]
    public async Task CreateAsync_WorkspaceFull_IsRefused()
    {
        await QueryAsync(db =>
        {
            for (var i = 0; i < CredentialService.MaxPerWorkspace; i++)
            {
                db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = $"C{i}", Kind = "echo" });
            }

            return db.SaveChangesAsync(Token);
        });

        var result = await WithServiceAsync(service => service.CreateAsync(Input("One more", "echo"), Actor, Token));

        Assert.Null(result.Credential);
        Assert.Contains(new CredentialProblem("name", "A workspace may have at most 100 credentials."), result.Problems);
    }

    [Theory]
    [InlineData("sk-new", "sk-new")]
    [InlineData("", null)]
    public async Task UpdateAsync_SecretGiven_ReplacesOrClearsIt(string given, string? stored)
    {
        var id = await CreateHostedAsync("sk-old");

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1" }, secrets: new() { ["apiKey"] = given }), Actor, Token));

        Assert.Equal(stored is not null, result!.Credential!.HasSecret);
        Assert.Equal(stored, await SecretAsync(id));
    }

    [Fact]
    public async Task UpdateAsync_StoredSecretsUnreadable_CanBeEnteredAgain()
    {
        var id = await CreateHostedAsync("sk-old");
        await UpdateRowAsync(id, row => row.ProtectedSecrets = new CredentialVault(new EphemeralDataProtectionProvider()).Protect("{}"));

        var result = await WithServiceAsync(service => service.UpdateAsync(
            id, Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1" }, secrets: new() { ["apiKey"] = "sk-again" }), Actor, Token));

        Assert.Empty(result!.Problems);
        Assert.Equal("sk-again", await SecretAsync(id));
    }

    [Fact]
    public async Task UpdateAsync_DifferentKind_IsRefused()
    {
        var id = await CreateHostedAsync("sk-old");

        var result = await WithServiceAsync(service => service.UpdateAsync(id, Input("Hosted", "echo"), Actor, Token));

        Assert.Equal("kind", Assert.Single(result!.Problems).Field);
    }

    [Fact]
    public async Task UpdateAsync_InvalidInput_ChangesNothing()
    {
        var id = await CreateHostedAsync("sk-old");

        var result = await WithServiceAsync(service => service.UpdateAsync(id, Input("Hosted", "openai-compatible"), Actor, Token));

        Assert.Equal(new CredentialProblem("baseUrl", "\"Base URL\" is required."), Assert.Single(result!.Problems));
        Assert.Equal("https://x.test/v1", (await WithServiceAsync(service => service.GetAsync(id, Token)))!.Settings["baseUrl"]);
    }

    [Fact]
    public async Task UpdateDeleteGetTest_UnknownId_FindNothing()
    {
        var id = Guid.NewGuid();

        Assert.Null(await WithServiceAsync(service => service.UpdateAsync(id, Input("X", "echo"), Actor, Token)));
        Assert.False(await WithServiceAsync(service => service.DeleteAsync(id, Actor, Token)));
        Assert.Null(await WithServiceAsync(service => service.GetAsync(id, Token)));
        Assert.Null(await WithServiceAsync(service => service.TestAsync(id, Token)));
    }

    [Fact]
    public async Task DeleteAsync_Credential_IsGoneAndAudited()
    {
        var id = await CreateHostedAsync("sk-old");

        Assert.True(await WithServiceAsync(service => service.DeleteAsync(id, Actor, Token)));

        Assert.Empty(await WithServiceAsync(service => service.ListAsync(Token)));
        Assert.Equal(AuditEventTypes.CredentialDeleted, (await QueryAsync(db => db.AuditEvents.IgnoreQueryFilters().OrderBy(row => row.Id).ToListAsync(Token)))[^1].Type);
    }

    [Fact]
    public async Task ListAsync_Credentials_AreSortedByName()
    {
        await WithServiceAsync(service => service.CreateAsync(Input("Zeta", "echo"), Actor, Token));
        await WithServiceAsync(service => service.CreateAsync(Input("Alpha", "echo"), Actor, Token));

        var list = await WithServiceAsync(service => service.ListAsync(Token));

        Assert.Equal(["Alpha", "Zeta"], list.Select(credential => credential.Name));
    }

    [Fact]
    public async Task ListAsync_KindTheServerDoesntOffer_IsShownAsExternal()
    {
        await QueryAsync(async db =>
        {
            db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Old", Kind = "retired" });
            return await db.SaveChangesAsync(Token);
        });

        Assert.False(Assert.Single(await WithServiceAsync(service => service.ListAsync(Token))).IsLocal);
    }

    [Fact]
    public async Task TestAsync_Credential_UsesItsDecryptedValues()
    {
        var id = (await WithServiceAsync(service => service.CreateAsync(
            Input("Fake", FakeKind.KindId, secrets: new() { ["token"] = "t-1" }), Actor, Token))).Credential!.Id;

        var result = await WithServiceAsync(service => service.TestAsync(id, Token));

        Assert.Equal("token=t-1", result!.Message);
    }

    [Fact]
    public async Task TestAsync_SecretsUnreadable_FailsWithAWayForward()
    {
        var id = await CreateHostedAsync("sk-old");
        await UpdateRowAsync(id, row => row.ProtectedSecrets = new CredentialVault(new EphemeralDataProtectionProvider()).Protect("{}"));

        var result = await WithServiceAsync(service => service.TestAsync(id, Token));

        Assert.False(result!.Succeeded);
        Assert.StartsWith("Enter them again", result.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arguments_Null_Throw()
    {
        await using var scope = _host.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<CredentialService>();

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.CreateAsync(null!, Actor, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.CreateAsync(Input("X", "echo"), null!, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.UpdateAsync(Guid.Empty, null!, Actor, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.UpdateAsync(Guid.Empty, Input("X", "echo"), null!, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.DeleteAsync(Guid.Empty, null!, Token));
    }

    private static CredentialInput Input(
        string name, string kind, Dictionary<string, string?>? settings = null, Dictionary<string, string?>? secrets = null) =>
        new(name, kind, settings ?? [], secrets ?? []);

    private async Task<Guid> CreateHostedAsync(string apiKey) =>
        (await WithServiceAsync(service => service.CreateAsync(
            Input("Hosted", "openai-compatible", settings: new() { ["baseUrl"] = "https://x.test/v1" }, secrets: new() { ["apiKey"] = apiKey }),
            Actor,
            Token))).Credential!.Id;

    private async Task<string?> SecretAsync(Guid id)
    {
        var row = await QueryAsync(db => db.Credentials.SingleAsync(row => row.Id == id, Token));
        return row.ProtectedSecrets is null
            ? null
            : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(_host.Services.GetRequiredService<CredentialVault>().Unprotect(row.ProtectedSecrets))!["apiKey"];
    }

    private Task UpdateRowAsync(Guid id, Action<Credential> change) => QueryAsync(async db =>
    {
        change(await db.Credentials.SingleAsync(row => row.Id == id, Token));
        return await db.SaveChangesAsync(Token);
    });

    private async Task<T> WithServiceAsync<T>(Func<CredentialService, Task<T>> action)
    {
        await using var scope = _host.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CredentialService>());
    }

    private async Task<T> QueryAsync<T>(Func<NeuRailDbContext, Task<T>> query)
    {
        await using var scope = _host.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>());
    }
}
