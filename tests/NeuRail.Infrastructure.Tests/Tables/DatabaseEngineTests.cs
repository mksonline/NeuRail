using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Tables.Engines;
using NeuRail.TestKit;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>One contract per database engine (R5.1, DEC-128): a third engine is one class and one registration.</summary>
public sealed partial class DatabaseEngineTests
{
    private readonly MemoryEngine _memory = new();
    private readonly ByteStores _stores = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThirdEngine_CredentialForm_OffersItsNameIdAndFields()
    {
        await using var host = await StartAsync();

        var kind = host.Services.GetRequiredService<CredentialKindRegistry>().Find(DatabaseCredentialKind.KindId)!;

        Assert.Equal("Database (SQLite, SQL Server, Memory)", kind.Name);
        Assert.Equal(["engine", "store", "path", "connectionString", "dataset"], kind.Fields.Select(field => field.Id));
        Assert.Equal("sqlite, sqlserver or memory", kind.Fields[0].Placeholder);
        Assert.Equal("The only dataset is planets.", Assert.Single(kind.Validate(Values("memory", (MemoryEngine.DatasetField, "stars")))).Message);
        Assert.Equal("Write sqlite, sqlserver or memory.", Assert.Single(kind.Validate(Values("oracle"))).Message);
    }

    [Fact]
    public async Task BuiltInEngines_CredentialForm_ReadsAsBefore()
    {
        await using var host = await TestHost.StartAsync();

        var kind = host.Services.GetRequiredService<CredentialKindRegistry>().Find(DatabaseCredentialKind.KindId)!;

        Assert.Equal("Database (SQLite, SQL Server)", kind.Name);
        Assert.Equal(
            ("sqlite", "sqlite or sqlserver", "sqlite for a database file in a document store; sqlserver for a SQL Server."),
            (kind.Fields[0].DefaultValue, kind.Fields[0].Placeholder, kind.Fields[0].Description));
        Assert.Equal(["connectionString"], kind.Fields.Where(field => field.Secret).Select(field => field.Id));
        Assert.Equal("Write sqlite or sqlserver.", Assert.Single(kind.Validate(Values("oracle"))).Message);
        Assert.False((await kind.TestAsync(Values("oracle"), Token)).Succeeded);
        Assert.False(kind.IsLocal(Values("oracle")));
    }

    [Fact]
    public async Task ThirdEngine_DataTable_ReadsThroughItsDialectAndQuoting()
    {
        await using var host = await StartAsync();

        var table = await ReadAsync(host, new DataTableQuery { Connection = new("Sky"), Table = "planets" });
        var refused = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(host, new DataTableQuery { Connection = new("Sky"), Sql = "DELETE FROM planets" }));

        Assert.Equal([("name", ColumnType.Text), ("moons", ColumnType.Number)], table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(["Mars", 2m], table.Rows[1]);
        Assert.StartsWith("FCH7401:", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["SELECT * FROM `planets`", "DELETE FROM planets"], _memory.Guarded);
    }

    [Fact]
    public async Task ThirdEngine_Ontology_DraftsItsTables()
    {
        await using var host = await StartAsync();
        await using var scope = host.CreateScope();
        var source = new OntologySource(OntologySourceKind.Database, "Sky");

        var draft = await scope.ServiceProvider.GetServices<IOntologyIntrospector>().Single(each => each.CanDraft(source)).DraftAsync(source, Token);

        Assert.Equal(["Planet"], draft.Classes.Keys);
        Assert.True(draft.Slots["name"].Identifier);
        Assert.Equal("integer", draft.Slots["moons"].Range);
    }

    [Fact]
    public async Task EngineWithoutADialect_ReadsNothing()
    {
        await using var host = await StartAsync(new MuteEngine());

        var refused = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(host, new DataTableQuery { Connection = new("Sky"), Table = "planets" }));

        Assert.Contains("can't check queries for Mute", refused.Message, StringComparison.Ordinal);
        await using var scope = host.CreateScope();
        var source = new OntologySource(OntologySourceKind.Database, "Sky");
        await Assert.ThrowsAsync<WidgetException>(() => scope.ServiceProvider.GetServices<IOntologyIntrospector>().Single(each => each.CanDraft(source)).DraftAsync(source, Token));
    }

    [Fact]
    public void DatabaseEngines_SameIdTwice_Throws() =>
        Assert.Contains("\"memory\"", Assert.Throws<ArgumentException>(() => new DatabaseEngines([_memory, new MemoryEngine()])).Message, StringComparison.Ordinal);

    [Fact]
    public async Task ChangeToken_Sqlite_FollowsTheFileAndSqlServerHasNone()
    {
        await using var host = await StartAsync();
        await using var scope = host.CreateScope();
        var files = scope.ServiceProvider.GetRequiredService<StoreFileReader>();
        var values = Values("sqlite", ("store", "$store:Data"), ("path", "shop.db"));
        _stores.Files["shop.db"] = [1, 2, 3];
        var before = await Engines.Sqlite.ChangeTokenAsync(values, files, Token);
        var again = await Engines.Sqlite.ChangeTokenAsync(values, files, Token);
        _stores.Files["shop.db"] = [1, 2, 4];

        Assert.NotNull(before);
        Assert.Equal(before, again);
        Assert.NotEqual(before, await Engines.Sqlite.ChangeTokenAsync(values, files, Token));
        Assert.Null(await Engines.SqlServer.ChangeTokenAsync(Values("sqlserver"), files, Token));
    }

    [Fact]
    public void Source_OutsideTheEngines_NeverNamesAnEngine()
    {
        // The dialects name themselves, and DbErrors reads NeuRail's own database; everything else asks the engine (R5.1).
        string[] own = ["SqliteEngine.cs", "SqlServerEngine.cs", "SqliteQueryDialect.cs", "SqlServerQueryDialect.cs", "DbErrors.cs"];
        var source = Path.Join(RepositoryFiles.Root, "src");
        var named = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".cs" or ".razor" && !own.Contains(Path.GetFileName(file)))
            .Where(file => !Path.GetRelativePath(source, file).Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .Where(file => EngineName().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(source, file));

        Assert.Empty(named);
    }

    [GeneratedRegex("\"(sqlite|sqlserver)\"|QueryDialect\\.DialectId|\\bis Sql(ite|Data|Server)")]
    private static partial Regex EngineName();

    private Task<TestHost> StartAsync() => StartAsync(_memory);

    private async Task<TestHost> StartAsync(DatabaseEngine engine)
    {
        var host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores).AddSingleton(engine));
        await using var scope = host.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("Sky", "database", new Dictionary<string, string?> { ["engine"] = engine.Id, [MemoryEngine.DatasetField] = "planets" }, new Dictionary<string, string?>()),
            new AuditActor("user-1"),
            Token);
        Assert.Empty(result.Problems);
        return host;
    }

    private static async Task<Table> ReadAsync(TestHost host, DataTableQuery query)
    {
        await using var scope = host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    private static CredentialValues Values(string engine, params (string Field, string Value)[] settings) =>
        new(settings.Append(("engine", engine)).ToDictionary(setting => setting.Item1, setting => setting.Item2), new Dictionary<string, string>());
}
