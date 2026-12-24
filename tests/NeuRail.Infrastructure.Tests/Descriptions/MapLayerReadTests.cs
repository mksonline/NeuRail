using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Tables.Engines;
using NeuRail.Infrastructure.Tests.Tables;
using NeuRail.TestKit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Infrastructure.Tests.Descriptions.SourceSaying;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>A named ontology follows what people said on its sources (R6.12, M21) wherever it is silent, in every read.</summary>
public sealed class MapLayerReadTests : IAsyncLifetime
{
    private const string Hr = """
        name: Hr
        classes:
          Employee:
            slots: [id, Email, city]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
          Customer:
            slots: [id, Email, colleague]
            annotations: { neurail.source: hr-db, neurail.table: Customers, neurail.status: confirmed }
          Pay:
            slots: [salary, town]
            annotations: { neurail.source: "$store:Data", neurail.table: pay.csv, neurail.status: confirmed }
          Planet:
            slots: [name, moons]
            annotations: { neurail.source: sky, neurail.table: planets, neurail.status: confirmed }
        slots:
          id: { identifier: true, range: integer }
          Email: {}
          colleague: { range: Employee, annotations: { neurail.column: id, neurail.status: confirmed } }
          city: {}
          town: {}
          salary: {}
          name: { identifier: true }
          moons: { range: integer }
        """;

    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DataTableQuery Employees => new() { Connection = new("hr-db"), Table = "Employees", Ontology = "Hr" };

    private static DataTableQuery Pay => new() { Store = "Data", Path = "pay.csv", Ontology = "Hr" };

    private static DataTableQuery Planets => new() { Connection = new("sky"), Table = "planets", Ontology = "Hr" };

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores).AddSingleton<DatabaseEngine>(new MemoryEngine()));
        _stores.Files["hr.db"] = InvoicesDb.Create("""
            CREATE TABLE Employees (id INTEGER PRIMARY KEY, Email TEXT, city TEXT);
            INSERT INTO Employees VALUES (1, 'ana@example.com', 'Lima');
            CREATE TABLE Customers (id INTEGER PRIMARY KEY, Email TEXT);
            INSERT INTO Customers VALUES (1, 'di@example.com');
            """);
        _stores.Files["pay.csv"] = Encoding.UTF8.GetBytes("salary,town\n10,Lima\n20,Oslo\n");
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = "Data", Kind = DocumentStoreKind.Local, Root = "Documents", Folder = "hr" });
        await db.SaveChangesAsync(Token);
        await AddAsync("Hr", Hr);
        var credentials = scope.ServiceProvider.GetRequiredService<CredentialService>();
        Assert.Empty((await credentials.CreateAsync(new("hr-db", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token)).Problems);
        Assert.Empty((await credentials.CreateAsync(new("sky", "database", new Dictionary<string, string?> { ["engine"] = "memory", ["dataset"] = "planets" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token)).Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task EveryFixtureOntology_NoEdits_FindsTheSameDocument()
    {
        await SayAsync("hr-db", "Employees", TurnOff("Email"));
        foreach (var file in Fixtures.Ontologies)
        {
            var text = Fixtures.ReadOntology(file);
            await AddAsync("x-" + file.Split('.')[0], text, OntologySerializer.Detect(text));

            Assert.Equal(OntologySerializer.Read(text).Document, await FindAsync("x-" + file.Split('.')[0]));
        }
    }

    [Fact]
    public async Task Whole_LoweredOnTheSource_ShowsUnderASilentOntology()
    {
        Assert.Equal("Email", await MaskedAsync(Employees));
        Assert.Equal("salary", await MaskedAsync(Pay));

        await SayAsync("hr-db", "Employees", Lower("Email"));
        await SayAsync("$store:Data", "pay.csv", Lower("salary"));

        Assert.Equal(string.Empty, await MaskedAsync(Employees));
        Assert.Equal(string.Empty, await MaskedAsync(Pay));
        Assert.Equal("Email", await MaskedAsync(Employees with { Table = "Customers" }));

        // A query's result doesn't say which table a column is of, so it shows once every table of the source with an Email lets it.
        Assert.Equal("Email", await MaskedAsync(Select("SELECT Email FROM Employees")));
        await SayAsync("hr-db", "Customers", Lower("Email"));
        Assert.Equal(string.Empty, await MaskedAsync(Select("SELECT Email FROM Employees")));
    }

    /// <summary>What was lowered goes on showing when the source changes, so the run says it until someone looks (DEC-133), also through an ontology.</summary>
    [Fact]
    public async Task Read_LoweredOnTheSourceThatChangedSince_Reminds()
    {
        await AddAsync("Own", Hr.Replace("  Email: {}", "  Email: { annotations: { neurail.sensitivity: internal } }", StringComparison.Ordinal));
        await SayAsync("hr-db", "Employees", Lower("Email"));
        await SayAsync("hr-db", "Customers", Lower("Email"));
        Assert.Empty(await RemindersAsync(Employees));

        _stores.Files["hr.db"] = InvoicesDb.Create("""
            CREATE TABLE Employees (id INTEGER PRIMARY KEY, Email INTEGER, city TEXT);
            INSERT INTO Employees VALUES (1, 5550100, 'Lima');
            CREATE TABLE Customers (id INTEGER PRIMARY KEY, Email TEXT);
            INSERT INTO Customers VALUES (1, 'di@example.com');
            """);

        Assert.Contains("Email was text and is a whole number", Assert.Single(await RemindersAsync(Employees)), StringComparison.Ordinal);
        Assert.Single(await RemindersAsync(Select("SELECT upper(e.Email) AS x FROM Employees e")));
        Assert.Equal(string.Empty, await MaskedAsync(Employees));

        // Nothing of it counts here: another table, and an ontology that says itself what shows.
        Assert.Empty(await RemindersAsync(Employees with { Table = "Customers" }));
        Assert.Empty(await RemindersAsync(Employees with { Ontology = "Own" }));
    }

    [Fact]
    public async Task Whole_LoweredOnTheSource_OntologySaysConfidential_IsMasked()
    {
        await AddAsync("Strict", Hr.Replace("  Email: {}", "  Email: { annotations: { neurail.sensitivity: confidential } }", StringComparison.Ordinal));
        await SayAsync("hr-db", "Employees", Lower("Email"));

        Assert.Equal("Email", await MaskedAsync(Employees with { Ontology = "Strict" }));
    }

    [Theory]
    [InlineData("SELECT c.Email FROM Customers c", "Email")]
    [InlineData("SELECT c.Email AS x FROM Customers c JOIN Employees e ON e.id = c.id", "x")]
    [InlineData("SELECT Email FROM Customers", "Email")]
    public async Task Select_LoweredOnAnotherTable_IsMasked(string sql, string masked)
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));

        Assert.Equal(masked, await MaskedAsync(Select(sql)));
    }

    [Fact]
    public async Task Select_BareNameInTwoSchemas_IsMasked()
    {
        // The ontology writes the table without its schema, so it doesn't say that it is the one that was lowered.
        await AddAsync("Bare", Hr.Replace("neurail.table: Employees", "neurail.table: main.Employees", StringComparison.Ordinal));
        await SayAsync("hr-db", "Employees", Lower("Email"));

        Assert.Equal("Email", await MaskedAsync(Employees with { Ontology = "Bare" }));
        Assert.Equal("Email", await MaskedAsync(Select("SELECT Email FROM Employees") with { Ontology = "Bare" }));
    }

    [Theory]
    [InlineData("SELECT Email FROM main.Employees", "")]
    [InlineData("SELECT e.Email FROM main . Employees e", "")]
    [InlineData("SELECT EMAIL FROM main.Employees", "Email")]
    [InlineData("SELECT e.Email, e.email AS other FROM main.Employees e", "Email,other")]
    [InlineData("SELECT Email FROM Employees", "Email")]
    [InlineData("SELECT Email AS x FROM Employees", "x")]
    [InlineData("SELECT e.Email FROM \"Employees\" e", "Email")]
    [InlineData("SELECT Employees.Email FROM Employees", "Email")]
    [InlineData("SELECT Email FROM main.Employees WHERE id IN (SELECT id FROM Employees)", "Email")]
    public async Task Select_NotWrittenAsWhatWasLowered_IsMasked(string sql, string masked)
    {
        // On a server with schemas, Employees alone is the login's own table or a synonym: not surely the one that was lowered.
        // Such a server can also tell Email from EMAIL, two columns of one table.
        await OnlyEmployeesAsync("main.Employees");
        await SayUnderASchemaAsync("main.Employees", Lower("Email"));

        Assert.Equal(masked, await MaskedAsync(Select(sql) with { Ontology = "One" }));
    }

    [Fact]
    public async Task Whole_WrittenAnotherWayThanWhatWasLowered_IsMasked()
    {
        await OnlyEmployeesAsync("main.Employees");
        await SayUnderASchemaAsync("main.Employees", Lower("Email"));
        // Two files on Linux.
        await SayAsync("$store:Data", "Pay.csv", Lower("salary"));
        await AddAsync("Files", Hr.Replace("neurail.table: pay.csv", "neurail.table: Pay.csv", StringComparison.Ordinal));

        Assert.Equal(string.Empty, await MaskedAsync(Employees with { Ontology = "One", Table = "main.Employees" }));
        Assert.Equal("Email", await MaskedAsync(Employees with { Ontology = "One" }));
        Assert.Equal("salary", await MaskedAsync(Pay with { Ontology = "Files" }));
    }

    [Fact]
    public async Task Whole_WhatTheMapSaysItself_CountsHoweverTheReadWritesTheTable()
    {
        // As before M21: only what comes from the source is held to its spelling.
        await OnlyEmployeesAsync("main.Employees", "Email: { annotations: { neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: test data } } }");
        await SayUnderASchemaAsync("main.Employees", Lower("city"));

        Assert.Equal(string.Empty, await MaskedAsync(Employees with { Ontology = "One" }));
        Assert.Equal(string.Empty, await MaskedAsync(Select("SELECT Email FROM Employees") with { Ontology = "One" }));
    }

    [Fact]
    public async Task Whole_ADatabaseWithoutSchemas_TakesTheNameInAnyCase()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));

        Assert.Equal(string.Empty, await MaskedAsync(Employees with { Table = "employees" }));
    }

    [Fact]
    public async Task Whole_TurnedOff_IsLeftOut()
    {
        await SayAsync("hr-db", "Employees", TurnOff("Email"));
        await SayAsync("$store:Data", "pay.csv", TurnOff("salary"));
        await SayAsync("sky", "planets", TurnOff("moons"));

        Assert.Equal(["id", "city"], await ColumnsAsync(Employees));
        Assert.Equal(["town"], await ColumnsAsync(Pay));
        Assert.Equal(["name"], await ColumnsAsync(Planets));
        Assert.Equal(["id", "Email"], await ColumnsAsync(Employees with { Table = "Customers" }));
        // With no ontology named, a Data Table still reads what it was asked for.
        Assert.Contains("Email", await ColumnsAsync(Employees with { Ontology = null }));
    }

    [Fact]
    public async Task Select_TurnedOff_IsRefused()
    {
        await SayAsync("hr-db", "Employees", TurnOff("Email"));
        await _host.SayAsync("hr-db", "Customers", new SourceEdits { Status = SourceEdits.Hidden });

        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Select("SELECT Email FROM Employees")));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Select("SELECT id FROM Employees WHERE Email LIKE 'a%'")));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Select("SELECT id FROM Customers")));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Employees with { Table = "Customers" }));
        Assert.Equal(["city"], await ColumnsAsync(Select("SELECT city FROM Employees")));
    }

    [Fact]
    public async Task Chat_TurnedOff_IsNotInThePack()
    {
        await _host.SayAsync("hr-db", "Employees", new SourceEdits
        {
            Aliases = ["crew"],
            Description = "The people we pay",
            Columns = new Dictionary<string, ColumnEdit>(StringComparer.Ordinal) { ["Email"] = TurnOff("Email").Edit },
        });

        var pack = OntologyContextPackBuilder.Build((await FindAsync("Hr"))!, "Which crew live where?").Text;

        Assert.Contains("The people we pay", pack, StringComparison.Ordinal);
        Assert.Contains("city", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("Email", pack, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OtherWorkspacesEdits_ChangeNothing()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"), TurnOff("city"));
        await using (var scope = _host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            var other = new Workspace { Id = Guid.NewGuid(), Name = "Other", CreatedAt = DateTime.UtcNow };
            db.Workspaces.Add(other);
            await db.SaveChangesAsync(Token);
            await db.SourceEdits.ExecuteUpdateAsync(set => set.SetProperty(row => row.WorkspaceId, other.Id), Token);
        }

        Assert.Equal("Email", await MaskedAsync(Employees));
        Assert.Equal(["id", "Email", "city"], await ColumnsAsync(Employees));
    }

    // SQLite lists its tables without a schema, so what was said on a server's table is stored as it is.
    private async Task SayUnderASchemaAsync(string name, (string Column, ColumnEdit Edit) said)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var key = OntologyTableKey.Of("hr-db", name);
        db.SourceEdits.Add(new SourceEdit
        {
            Id = Guid.NewGuid(),
            Source = key.Source,
            Table = key.Table,
            Object = name,
            SourceName = "hr-db",
            Name = name,
            Edits = new SourceEdits { Columns = new Dictionary<string, ColumnEdit> { [said.Column] = said.Edit } }.Write(),
            Version = 1,
        });
        await db.SaveChangesAsync(Token);
    }

    private Task OnlyEmployeesAsync(string table, string email = "Email: {}") => AddAsync("One", $$"""
        classes:
          Employee: { slots: [id, Email, city], annotations: { neurail.source: hr-db, neurail.table: {{table}}, neurail.status: confirmed } }
        slots:
          id: { identifier: true, range: integer }
          {{email}}
          city: {}
        """);

    private static DataTableQuery Select(string sql) => new() { Connection = new("hr-db"), Sql = sql, Ontology = "Hr" };

    private Task SayAsync(string source, string name, params (string Column, ColumnEdit Edit)[] edits) => _host.SayAsync(source, name, edits);

    private async Task AddAsync(string name, string document, OntologyFormat format = OntologyFormat.Yaml)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Ontologies.Add(new OntologyRecord { Id = Guid.NewGuid(), Name = name, Document = document.ReplaceLineEndings("\n"), Format = format, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(Token);
    }

    private async Task<OntologyDocument?> FindAsync(string name)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOntologies>().FindAsync(name, Token);
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    private async Task<List<string>> RemindersAsync(DataTableQuery query)
    {
        var issues = new List<ValidationIssue>();
        await ReadAsync(query with { Report = issues.Add });
        return [.. issues.Where(issue => issue.Code == IssueCodes.SourceChangedSinceReview).Select(issue => issue.Message)];
    }

    private async Task<string> MaskedAsync(DataTableQuery query) =>
        string.Join(',', (await ReadAsync(query)).Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name));

    private async Task<IEnumerable<string>> ColumnsAsync(DataTableQuery query) => (await ReadAsync(query)).Columns.Select(column => column.Name);
}
