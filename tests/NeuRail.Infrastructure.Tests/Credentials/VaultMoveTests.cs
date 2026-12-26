using System.Text.Json;
using NeuRail.Infrastructure.Vaults;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// The move of rows to the vault at start-up (R10.4, DEC-171), from rows as Iteration 9 wrote them: every AI connection
/// becomes an assistant of the same name and, if it has a key, a credential bound to its host; nothing is lost, nothing
/// is moved twice, and a clash of names fails closed.
/// </summary>
public sealed class VaultMoveTests : IAsyncLifetime
{
    private const string Key = "sk-old-secret-0123456789";

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task RunAsync_ConnectionWithAKey_BecomesAnAssistantAndACredentialBoundToItsHost()
    {
        await SeedAsync(db => db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key)));

        var moved = await MoveAsync();

        Assert.Equal(1, moved);
        var assistant = Assert.Single(await QueryAsync(db => db.Assistants.ToListAsync(Token)));
        Assert.Equal(("Hosted", "openai-compatible", "Hosted"), (assistant.Name, assistant.Provider, assistant.CredentialName));
        Assert.Equal("https://api.example.com/v1", ModelConnections.ReadSettings(assistant)["baseUrl"]);
        var key = Assert.Single(await QueryAsync(db => db.ApiKeys.ToListAsync(Token)));
        Assert.Equal(("Hosted", "api.example.com"), (key.Name, key.Hosts));
        Assert.DoesNotContain(Key, key.ProtectedValue, StringComparison.Ordinal);
        Assert.Equal(Key, _host.Services.GetRequiredService<ApiKeyVault>().Unprotect(key.ProtectedValue));
        Assert.Empty(await QueryAsync(db => db.Credentials.ToListAsync(Token)));
    }

    [Fact]
    public async Task RunAsync_MovedConnection_OpensByItsOldNameWithItsOldKey()
    {
        await SeedAsync(db => db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key)));
        await MoveAsync();

        await using var scope = _host.CreateScope();
        var connection = await scope.ServiceProvider.GetRequiredService<ModelConnections>().OpenAsync("Hosted", "advice", Token);

        Assert.Equal(("openai-compatible", Key, false), (connection.Kind.Id, connection.Values.Get("apiKey"), connection.IsLocal));
    }

    [Fact]
    public async Task RunAsync_ConnectionsWithoutAKey_BecomeAssistantsWithoutACredential()
    {
        await SeedAsync(db => db.Credentials.AddRange(
            Connection("Local Ollama", "ollama", "http://localhost:11434", null),
            new Credential { Id = Guid.NewGuid(), Name = "Echo", Kind = "echo", CreatedAt = Old, UpdatedAt = Old }));

        var moved = await MoveAsync();

        Assert.Equal(2, moved);
        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal([("Echo", "echo", null), ("Local Ollama", "ollama", null)], assistants.Select(row => (row.Name, row.Provider, row.CredentialName)));
        Assert.Equal(Old, assistants[0].CreatedAt);
        Assert.Empty(await QueryAsync(db => db.ApiKeys.ToListAsync(Token)));
    }

    [Fact]
    public async Task RunAsync_AssistantThatTalkedThroughIt_GetsItsProviderAddressAndKeyAndKeepsItsSetup()
    {
        await SeedAsync(db =>
        {
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
            db.Assistants.Add(Preset("Writer", "hosted", "gpt-4o-mini"));
        });

        await MoveAsync();

        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal(["Hosted", "Writer"], assistants.Select(row => row.Name));
        var writer = assistants[1];
        Assert.Equal(("openai-compatible", "Hosted", "gpt-4o-mini"), (writer.Provider, writer.CredentialName, writer.Model));
        Assert.Equal(["gpt-4o-mini"], ModelConnections.ReadModels(writer));
        Assert.Equal("https://api.example.com/v1", ModelConnections.ReadSettings(writer)["baseUrl"]);
        Assert.Equal(("critic", "Be brief.", 0.3, 200), (writer.Role, writer.SystemPrompt, writer.Temperature, writer.MaxOutputTokens));

        // The connection's own assistant offers the models its assistants used.
        Assert.Equal(["gpt-4o-mini"], ModelConnections.ReadModels(assistants[0]));
    }

    [Fact]
    public async Task RunAsync_AssistantNamedAsItsOwnConnection_KeepsTheNameAndIsTheOnlyOne()
    {
        await SeedAsync(db =>
        {
            db.Credentials.Add(Connection("Local", "ollama", "http://localhost:11434", null));
            db.Assistants.Add(Preset("Local", "Local", "llama3.2"));
        });

        await MoveAsync();

        var assistant = Assert.Single(await QueryAsync(db => db.Assistants.ToListAsync(Token)));
        Assert.Equal(("Local", "ollama", "llama3.2", "critic"), (assistant.Name, assistant.Provider, assistant.Model, assistant.Role));
    }

    // Q3: a workflow that names "Shared" must not start talking to the other provider, so neither keeps the bare name.
    [Fact]
    public async Task RunAsync_NameThatIsAlsoAnAssistantOfAnotherConnection_NeitherKeepsIt()
    {
        await SeedAsync(db =>
        {
            db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Shared", Kind = "echo", CreatedAt = Old, UpdatedAt = Old });
            db.Credentials.Add(Connection("Other", "ollama", "http://localhost:11434", null));
            db.Assistants.Add(Preset("Shared", "Other", "llama3.2"));
            db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = "Docs", IndexCredential = "Shared", IndexModel = "echo", CreatedAt = Old, UpdatedAt = Old });
            db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = "P", Configuration = """{"defaultAssistant":"Shared","credentials":["Shared"]}""", CreatedAt = Old, UpdatedAt = Old });
        });

        await MoveAsync();

        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal(
            [("Other", "ollama"), ("Shared (assistant)", "ollama"), ("Shared (connection)", "echo")],
            assistants.Select(row => (row.Name, row.Provider)));
        Assert.Equal("Shared (connection)", (await QueryAsync(db => db.DocumentStores.SingleAsync(Token))).IndexCredential);
        using var configuration = JsonDocument.Parse((await QueryAsync(db => db.Projects.SingleAsync(Token))).Configuration!);
        Assert.Equal("Shared (assistant)", configuration.RootElement.GetProperty("defaultAssistant").GetString());
        Assert.Equal(["Shared (assistant)", "Shared (connection)"], configuration.RootElement.GetProperty("assistants").EnumerateArray().Select(name => name.GetString()));
        await using var scope = _host.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ModelConnections>().IsLocalAsync("Shared", Token));
    }

    [Fact]
    public async Task RunAsync_DatabaseConnection_StaysWhole()
    {
        var secrets = Protect(new() { ["connectionString"] = "Server=db.example;Database=Sales;Password=p" });
        await SeedAsync(db => db.Credentials.Add(new Credential
        {
            Id = Guid.NewGuid(),
            Name = "Sales",
            Kind = "database",
            Settings = """{"engine":"sqlserver"}""",
            ProtectedSecrets = secrets,
            CreatedAt = Old,
            UpdatedAt = Old,
        }));

        var moved = await MoveAsync();

        Assert.Equal(0, moved);
        var row = Assert.Single(await QueryAsync(db => db.Credentials.ToListAsync(Token)));
        Assert.Equal(("Sales", "database", secrets), (row.Name, row.Kind, row.ProtectedSecrets));
        Assert.Empty(await QueryAsync(db => db.Assistants.ToListAsync(Token)));
        Assert.Empty(await QueryAsync(db => db.ApiKeys.ToListAsync(Token)));
    }

    [Fact]
    public async Task RunAsync_Twice_ChangesNothingTheSecondTime()
    {
        await SeedAsync(db =>
        {
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
            db.Assistants.Add(Preset("Writer", "Hosted", "gpt-4o-mini"));
        });
        await MoveAsync();
        var before = await SnapshotAsync();

        var again = await MoveAsync();

        Assert.Equal(0, again);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Single(await QueryAsync(db => db.AuditEvents.IgnoreQueryFilters().Where(row => row.Type == VaultMove.AuditEventType).ToListAsync(Token)));
    }

    [Fact]
    public async Task RunAsync_SecretThatCantBeReadHere_StaysACredentialAndMakesNoAssistant()
    {
        await SeedAsync(db => db.Credentials.Add(new Credential
        {
            Id = Guid.NewGuid(),
            Name = "Hosted",
            Kind = "openai-compatible",
            Settings = """{"baseUrl":"https://api.example.com/v1"}""",
            ProtectedSecrets = "not-from-this-key-ring",
            CreatedAt = Old,
            UpdatedAt = Old,
        }));

        var moved = await MoveAsync();

        Assert.Equal(0, moved);
        Assert.Equal("not-from-this-key-ring", Assert.Single(await QueryAsync(db => db.Credentials.ToListAsync(Token))).ProtectedSecrets);
        Assert.Empty(await QueryAsync(db => db.Assistants.ToListAsync(Token)));
        Assert.Empty(await QueryAsync(db => db.ApiKeys.ToListAsync(Token)));
    }

    [Fact]
    public async Task RunAsync_UnreadableConnectionWhoseNameAnAssistantOfAnotherConnectionHas_TheAssistantGivesUpTheName()
    {
        // "Hosted" meant the connection that can't be moved: the assistant that talked through "Other" must not answer for it.
        await SeedAsync(db =>
        {
            db.Credentials.Add(new Credential
            {
                Id = Guid.NewGuid(),
                Name = "Hosted",
                Kind = "openai-compatible",
                Settings = """{"baseUrl":"https://api.example.com/v1"}""",
                ProtectedSecrets = "not-from-this-key-ring",
                CreatedAt = Old,
                UpdatedAt = Old,
            });
            db.Credentials.Add(Connection("Other", "ollama", "http://localhost:11434", null));
            db.Assistants.Add(Preset("Hosted", "Other", "llama3.2"));
            db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = "P", Configuration = """{"assistants":["Hosted"]}""", CreatedAt = Old, UpdatedAt = Old });
        });

        await MoveAsync();
        var once = await SnapshotAsync();
        await MoveAsync();

        Assert.Equal(once, await SnapshotAsync());
        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal([("Hosted (assistant)", "ollama"), ("Other", "ollama")], assistants.Select(row => (row.Name, row.Provider)));
        Assert.Equal("Hosted", Assert.Single(await QueryAsync(db => db.Credentials.ToListAsync(Token))).Name);
        using var configuration = JsonDocument.Parse((await QueryAsync(db => db.Projects.SingleAsync(Token))).Configuration!);
        // The project allowed every connection, so "Other" joins its list; "Hosted" isn't an assistant and isn't in it.
        Assert.Equal(["Hosted (assistant)", "Other"], configuration.RootElement.GetProperty("assistants").EnumerateArray().Select(name => name.GetString()));
        await using var scope = _host.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<ModelConnections>().IsLocalAsync("Hosted", Token));
    }

    [Fact]
    public async Task RunAsync_ConnectionNamedAsTheNewNameOfAnother_EachGetsANameOfItsOwn()
    {
        await SeedAsync(db =>
        {
            db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "Shared", Kind = "echo", CreatedAt = Old, UpdatedAt = Old });
            db.Credentials.Add(Connection("Shared (connection)", "ollama", "http://localhost:11434", null));
            db.Credentials.Add(Connection("Other", "ollama", "http://localhost:11434", null));
            db.Assistants.Add(Preset("Shared", "Other", "llama3.2"));
        });

        var moved = await MoveAsync();

        Assert.Equal(3, moved);
        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal(
            [("Other", "ollama"), ("Shared (assistant)", "ollama"), ("Shared (connection)", "ollama"), ("Shared (connection) 2", "echo")],
            assistants.Select(row => (row.Name, row.Provider)));
    }

    [Fact]
    public async Task RunAsync_WorkspaceWithARowThatCantBeMoved_StaysWholeAndTheOthersMove()
    {
        var other = Guid.NewGuid();
        await SeedAsync(db =>
        {
            db.Workspaces.Add(new Workspace { Id = other, Name = "Other", CreatedAt = Old });
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
        });
        await using (var scope = _host.CreateScope())
        await using (var theirs = new NeuRailDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>(), new FixedWorkspaceContext(other)))
        {
            var broken = Connection("Broken", "openai-compatible", "https://api.example.com/v1", Key);
            broken.Settings = "{ this is not what NeuRail wrote";
            theirs.Credentials.AddRange(Connection("Fine", "ollama", "http://localhost:11434", null), broken);
            await theirs.SaveChangesAsync(Token);
        }

        var moved = await MoveAsync();

        Assert.Equal(1, moved);
        Assert.Equal(_host.WorkspaceId, Assert.Single(await QueryAsync(db => db.Assistants.IgnoreQueryFilters().ToListAsync(Token))).WorkspaceId);
        var left = await QueryAsync(db => db.Credentials.IgnoreQueryFilters().OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal([(other, "Broken"), (other, "Fine")], left.Select(row => (row.WorkspaceId, row.Name)));
        Assert.Equal(_host.WorkspaceId, Assert.Single(await QueryAsync(db => db.ApiKeys.IgnoreQueryFilters().ToListAsync(Token))).WorkspaceId);
    }

    [Fact]
    public async Task RunAsync_ListThatNoLongerFits_AllowsNoAssistantRatherThanEveryOne()
    {
        // The project limited its connections. Its list with the new names doesn't fit, so it allows none: never all.
        const string Start = "{\"credentials\":[\"Hosted\"],\"variables\":[{\"name\":\"v\",\"value\":\"";
        const string End = "\"}]}";
        var configuration = Start + new string('x', Project.MaxConfigurationLength - 18 - Start.Length - End.Length) + End;
        await SeedAsync(db =>
        {
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
            db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = "P", Configuration = configuration, CreatedAt = Old, UpdatedAt = Old });
        });

        await MoveAsync();

        var stored = (await QueryAsync(db => db.Projects.SingleAsync(Token))).Configuration!;
        Assert.True(stored.Length <= Project.MaxConfigurationLength);
        using var read = JsonDocument.Parse(stored);
        Assert.Empty(read.RootElement.GetProperty("assistants").EnumerateArray());
        Assert.Equal(["Hosted"], read.RootElement.GetProperty("credentials").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task RunAsync_KeyNameTakenOrNotAReferenceName_GetsOneThatIs()
    {
        await SeedAsync(db =>
        {
            db.ApiKeys.Add(new ApiKey { Id = Guid.NewGuid(), Name = "Hosted", ProtectedValue = "x", Hosts = "api.other.com", CreatedAt = Old, UpdatedAt = Old, ValueSetAt = Old });
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
            db.Credentials.Add(Connection("My OpenAI (work)", "openai-compatible", "https://api.example.com/v1", Key));
        });

        await MoveAsync();

        var assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal([("Hosted", "Hosted_2"), ("My OpenAI (work)", "My_OpenAI__work")], assistants.Select(row => (row.Name, row.CredentialName)));
        var keys = await QueryAsync(db => db.ApiKeys.OrderBy(row => row.Name).ToListAsync(Token));
        Assert.Equal([("Hosted", "api.other.com"), ("Hosted_2", "api.example.com"), ("My_OpenAI__work", "api.example.com")], keys.Select(row => (row.Name, row.Hosts)));
    }

    [Fact]
    public async Task RunAsync_TwoWorkspaces_EachKeepsItsOwn()
    {
        var other = Guid.NewGuid();
        await SeedAsync(db =>
        {
            db.Workspaces.Add(new Workspace { Id = other, Name = "Other", CreatedAt = Old });
            db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key));
        });
        await using (var scope = _host.CreateScope())
        await using (var theirs = new NeuRailDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>(), new FixedWorkspaceContext(other)))
        {
            theirs.Credentials.Add(Connection("Hosted", "ollama", "http://localhost:11434", null));
            await theirs.SaveChangesAsync(Token);
        }

        var moved = await MoveAsync();

        Assert.Equal(2, moved);
        var all = await QueryAsync(db => db.Assistants.IgnoreQueryFilters().OrderBy(row => row.Provider).ToListAsync(Token));
        Assert.Equal([(other, "ollama", null), (_host.WorkspaceId, "openai-compatible", "Hosted")], all.Select(row => (row.WorkspaceId, row.Provider, row.CredentialName)));
        Assert.Equal(_host.WorkspaceId, Assert.Single(await QueryAsync(db => db.ApiKeys.IgnoreQueryFilters().ToListAsync(Token))).WorkspaceId);
    }

    [Fact]
    public async Task RunAsync_Moves_AreAuditedWithoutNamesOrSecrets()
    {
        await SeedAsync(db => db.Credentials.Add(Connection("Hosted", "openai-compatible", "https://api.example.com/v1", Key)));

        await MoveAsync();

        var audit = Assert.Single(await QueryAsync(db => db.AuditEvents.IgnoreQueryFilters().Where(row => row.Type == VaultMove.AuditEventType).ToListAsync(Token)));
        Assert.Equal(_host.WorkspaceId, audit.WorkspaceId);
        Assert.Equal("""{"connections":1,"renamed":0}""", audit.Details);
    }

    public static TheoryData<string, string?> Configurations => new()
    {
        // No list: everything was allowed, and still is.
        { """{"widgetTimeoutSeconds":30}""", null },
        // The connections it allowed become assistants it allows, beside the assistants there were.
        { """{"credentials":["Hosted"]}""", """["Writer","Hosted"]""" },
        // A connection it didn't allow stays out.
        { """{"credentials":["Sales"]}""", """["Writer"]""" },
        // It limited assistants only: every connection was allowed, so each joins the list.
        { """{"assistants":["Writer"]}""", """["Writer","Hosted","Local (connection)"]""" },
        // It limited both.
        { """{"credentials":["local"],"assistants":[]}""", """["Local (connection)"]""" },
    };

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Configuration_AllowLists_LetInWhatTheyLetInBefore(string json, string? assistants)
    {
        var changed = VaultMove.Configuration(
            json, ["Writer"], ["Hosted", "Local"], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Local"] = "Local (connection)" }, new Dictionary<string, string>());

        if (assistants is null)
        {
            Assert.Null(changed);
            return;
        }

        using var document = JsonDocument.Parse(changed!);
        Assert.Equal(assistants, document.RootElement.GetProperty("assistants").GetRawText());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public void Configuration_Unreadable_IsLeftAlone(string json) =>
        Assert.Null(VaultMove.Configuration(json, [], ["Hosted"], new Dictionary<string, string>(), new Dictionary<string, string>()));

    [Theory]
    [InlineData("Hosted", "Hosted")]
    [InlineData(" My OpenAI (work) ", "My_OpenAI__work")]
    [InlineData("1st", "_1st")]
    [InlineData("()", "key")]
    public void KeyName_AnyConnectionName_IsAReferenceName(string connection, string expected)
    {
        var name = VaultMove.KeyName(connection);

        Assert.Equal(expected, name);
        Assert.True(Core.References.ReferenceNames.IsValid(name));
    }

    private static readonly DateTime Old = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);

    // An AI connection as Iteration 9 stored it: the address among the settings, the key encrypted by the credential vault.
    private Credential Connection(string name, string kind, string baseUrl, string? apiKey) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Kind = kind,
        Settings = JsonSerializer.Serialize(new Dictionary<string, string> { ["baseUrl"] = baseUrl }),
        ProtectedSecrets = apiKey is null ? null : Protect(new() { ["apiKey"] = apiKey }),
        CreatedAt = Old,
        UpdatedAt = Old,
    };

    // An assistant as Iteration 9 stored it: a saved setup that names a connection, and has no provider of its own.
    private static Assistant Preset(string name, string connection, string model) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        CredentialName = connection,
        Model = model,
        Role = "critic",
        SystemPrompt = "Be brief.",
        Temperature = 0.3,
        MaxOutputTokens = 200,
        CreatedAt = Old,
        UpdatedAt = Old,
    };

    private string Protect(Dictionary<string, string> secrets) =>
        CredentialRows.ProtectSecrets(secrets, _host.Services.GetRequiredService<CredentialVault>())!;

    private async Task<int> MoveAsync()
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<VaultMove>().RunAsync(Token);
    }

    private async Task SeedAsync(Action<NeuRailDbContext> seed)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        seed(db);
        await db.SaveChangesAsync(Token);
    }

    private async Task<T> QueryAsync<T>(Func<NeuRailDbContext, Task<T>> query)
    {
        await using var scope = _host.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>());
    }

    // Everything the move writes, as text, to compare two states.
    private async Task<string> SnapshotAsync() => JsonSerializer.Serialize(new
    {
        Assistants = await QueryAsync(db => db.Assistants.OrderBy(row => row.Name).ToListAsync(Token)),
        Keys = await QueryAsync(db => db.ApiKeys.OrderBy(row => row.Name).ToListAsync(Token)),
        Credentials = await QueryAsync(db => db.Credentials.OrderBy(row => row.Name).ToListAsync(Token)),
    });
}
