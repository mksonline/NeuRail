using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Tests.Tables;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>
/// Data Tables on one source share its tags (R6.1 to R6.4, DEC-132). In <c>People</c> only <c>contact</c> is sensitive, and
/// only its values say so: a read of two rows can't tell by itself.
/// </summary>
public sealed class SharedTagTests : IAsyncLifetime
{
    private const string Emails = "ana@example.com,bo@example.com,cy@example.com,di@example.com";

    private readonly ByteStores _stores = new();
    private readonly FakeOntologies _ontologies = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores).AddScoped<IOntologies>(_ => _ontologies));
        _stores.Files["hr.db"] = Database("contact TEXT, city TEXT");
        _stores.Files["hr/people.csv"] = Csv("contact");
        await using var scope = _host.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("hr-db", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>()),
            new AuditActor("user-1"),
            Token);
        Assert.Empty(saved.Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task ReadAsync_AShortReadAfterAWholeOne_MasksWhatThatOneFound()
    {
        Assert.Equal(string.Empty, await MaskedAsync(People with { MaxRows = 2 }));
        Assert.Equal("contact", await MaskedAsync(People));

        Assert.Equal("contact", await MaskedAsync(People with { MaxRows = 2 }));
    }

    [Fact]
    public async Task ReadAsync_AShortReadOfAFile_LearnsFromTheRowsThatTypeIt() =>
        Assert.Equal("contact", await MaskedAsync(File("hr/people.csv") with { MaxRows = 2 }));

    [Theory]
    [InlineData("SELECT contact AS c, city FROM People LIMIT 1", "c")]
    [InlineData("SELECT city FROM People LIMIT 1", "")]
    [InlineData("SELECT * FROM people LIMIT 1", "contact")]
    [InlineData("SELECT p.'contact' AS c FROM main.\"People\" p LIMIT 1", "c")]
    [InlineData("SELECT lower(CONTACT) AS c FROM People LIMIT 1", "c")]
    [InlineData("WITH q AS (SELECT * FROM People LIMIT 1) SELECT id AS a, city AS b FROM q", "a,b")]
    [InlineData("SELECT id AS a FROM People WHERE id = 1 UNION SELECT contact FROM People WHERE id = 1", "a")]
    [InlineData("SELECT COUNT(contact) AS n FROM People", "")]
    [InlineData("SELECT 'contact' AS c FROM Orders LIMIT 1", "")]
    public async Task ReadAsync_AQueryOnADescribedTable_MasksWhatComesFromTheColumn(string sql, string masked)
    {
        await ReadAsync(People);

        Assert.Equal(masked, await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = sql }));
    }

    [Theory]
    [InlineData("SELECT j.value AS c FROM People p, json_each(json_array(p.contact)) j LIMIT 1", "c")]
    [InlineData("SELECT *, id IS DISTINCT FROM 0 AS a, contact AS b FROM People LIMIT 1", "contact,b")]
    [InlineData("SELECT rowid AS x FROM People LIMIT 1", "")]
    public async Task ReadAsync_AQueryThatHidesWhereItComesFrom_StillMasks(string sql, string masked)
    {
        await ReadAsync(People);

        Assert.Equal(masked, await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = sql }));
    }

    [Theory]
    [InlineData("SELECT rowid AS x FROM Patients", "x")]
    [InlineData("SELECT oid AS x, note FROM Patients", "x")]
    [InlineData("SELECT * FROM Patients LIMIT 1", "ssn,Column3")]
    public async Task ReadAsync_AKeyOrANameNoFormulaCanWrite_IsStillFound(string sql, string masked)
    {
        _stores.Files["hr.db"] = InvoicesDb.Create(
            $"CREATE TABLE Patients (ssn INTEGER PRIMARY KEY, note TEXT, \"\u7535\u8bdd\" TEXT); {Rows(email => $"INSERT INTO Patients (note, \"\u7535\u8bdd\") VALUES ('a', '{email}');")}");
        await ReadAsync(new DataTableQuery { Connection = new("hr-db"), Table = "Patients" });

        Assert.Equal(masked, await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = sql }));
    }

    [Theory]
    [InlineData("SELECT salary AS pay, id FROM (SELECT 1 AS salary, 2 AS id)", "pay,id")]
    [InlineData("SELECT contact AS email_1, id AS a FROM People LIMIT 1", "email_1")]
    [InlineData("SELECT phone.id AS a FROM People AS phone LIMIT 1", "a")]
    public async Task ReadAsync_AQueryOnATableNobodyDescribed_GoesByTheNamesItWrites(string sql, string masked) =>
        Assert.Equal(masked, await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = sql }));

    [Fact]
    public async Task ReadAsync_AQueryAlone_DescribesNothing()
    {
        await ReadAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT * FROM People" });

        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task ReadAsync_OneTableWrittenTwoWays_HasOneDescription()
    {
        await ReadAsync(People);
        await ReadAsync(People with { Table = "main.people" });
        await ReadAsync(File("hr/people.csv"));
        await ReadAsync(File("/HR\\people.csv"));

        var rows = await RowsAsync();

        Assert.Equal(["$store:Data hr/people.csv", "hr-db People"], rows.Select(row => $"{row.SourceName} {row.Name}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_AWholeTable_KeepsItsStructureAndNoValue()
    {
        await ReadAsync(People);

        var row = Assert.Single(await RowsAsync());

        Assert.Equal(
            [new("id", "integer", Key: true), new("contact"), new("city"), new("Order No", "integer", Required: true, Target: "Orders")],
            DescribedColumn.Read(row.Columns));
        Assert.Equal(["contact"], SourceDescriptionStore.TagsOf(row));
        var stored = string.Join('|', typeof(SourceDescription).GetProperties().Where(property => property.PropertyType == typeof(string)).Select(property => property.GetValue(row)));
        Assert.DoesNotContain("example.com", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Lima", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_TheSchemaChanged_DescribesItAgainAndKeepsTheTags()
    {
        await ReadAsync(People);
        _stores.Files["hr.db"] = Database("contact TEXT, team TEXT");
        await ReadAsync(People with { MaxRows = 2 });
        var changed = Assert.Single(await RowsAsync());
        _stores.Files["hr.db"] = Database("team TEXT");
        await ReadAsync(People);
        _stores.Files["hr.db"] = Database("contact TEXT, team TEXT");

        Assert.Equal(["id", "contact", "team", "Order No"], DescribedColumn.Read(changed.Columns).Select(column => column.Name));
        Assert.Equal("contact", await MaskedAsync(People with { MaxRows = 2 }));
    }

    [Fact]
    public async Task ReadAsync_NothingChanged_WritesNothing()
    {
        await ReadAsync(People);
        var before = Assert.Single(await RowsAsync());
        await ReadAsync(People);
        await ReadAsync(People with { MaxRows = 1 });

        Assert.Equal(before.Version, Assert.Single(await RowsAsync()).Version);
    }

    [Fact]
    public async Task ReadAsync_AColumnWithASpace_IsFoundByBothItsNames()
    {
        _stores.Files["hr.db"] = InvoicesDb.Create(
            $"CREATE TABLE People (id INTEGER PRIMARY KEY, \"home contact\" TEXT); {Rows(email => $"INSERT INTO People (\"home contact\") VALUES ('{email}');")}");
        await ReadAsync(People);

        Assert.Equal("home_contact", await MaskedAsync(People with { MaxRows = 1 }));
        Assert.Equal("c", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT \"home contact\" AS c FROM People LIMIT 1" }));
        Assert.Equal("home_contact", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT * FROM People LIMIT 1" }));
    }

    [Theory]
    [InlineData("", "contact")]
    [InlineData(", annotations: { neurail.sensitivity: internal }", "")]
    public async Task ReadAsync_UnderAnOntology_AStatedLabelWinsAndSilenceDoesNot(string stated, string masked)
    {
        _ontologies.Add("Hr", $$"""
            id: https://neurail.local/onto/hr
            name: Hr
            classes:
              Person:
                slots: [id, contact]
                annotations: { neurail.source: hr-db, neurail.table: People, neurail.status: confirmed }
            slots:
              id: { range: integer }
              contact: { range: string{{stated}} }
            """);
        await ReadAsync(People);

        Assert.Equal(masked, await MaskedAsync(People with { MaxRows = 2, Ontology = "Hr" }));
        Assert.Equal(masked.Length == 0 ? string.Empty : "c", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT contact AS c FROM People LIMIT 1", Ontology = "Hr" }));
    }

    [Fact]
    public async Task ReadAsync_UnderAnOntologyThatLeavesAColumnOut_FindsANameNoFormulaCanWrite()
    {
        _stores.Files["hr.db"] = InvoicesDb.Create(
            $"CREATE TABLE People (id INTEGER PRIMARY KEY, name TEXT, \"\u7535\u8bdd\" TEXT); {Rows(email => $"INSERT INTO People (name, \"\u7535\u8bdd\") VALUES ('a', '{email}');")}");
        _ontologies.Add("Hr", """
            id: https://neurail.local/onto/hr
            name: Hr
            classes:
              Person:
                slots: [id, phone_no]
                annotations: { neurail.source: hr-db, neurail.table: People, neurail.status: confirmed }
            slots:
              id: { range: integer }
              phone_no: { range: string, annotations: { neurail.column: "\u7535\u8bdd" } }
            """);
        await ReadAsync(People);

        Assert.Equal("Column2", await MaskedAsync(People with { MaxRows = 2, Ontology = "Hr" }));
    }

    [Theory]
    [InlineData("contact", "c")]
    [InlineData("contact: { range: string, annotations: { neurail.sensitivity: internal } }", "")]
    public async Task ReadAsync_AnotherTableStatesTheSameColumn_SaysNothingOfThisOne(string mine, string masked)
    {
        var name = mine.Split(':')[0];
        _ontologies.Add("Hr", $$"""
            id: https://neurail.local/onto/hr
            name: Hr
            classes:
              Person:
                slots: [id, {{name}}]
                annotations: { neurail.source: hr-db, neurail.table: People, neurail.status: confirmed }
              Order:
                slots: [order_contact]
                annotations: { neurail.source: hr-db, neurail.table: Orders, neurail.status: confirmed }
            slots:
              id: { range: integer }
              order_contact: { range: string, annotations: { neurail.column: contact, neurail.sensitivity: internal } }
              {{(mine == name ? name + ": { range: string }" : mine)}}
            """);
        await ReadAsync(People);

        Assert.Equal(masked, await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT contact AS c FROM People LIMIT 1", Ontology = "Hr" }));
    }

    [Fact]
    public async Task ReadAsync_AWorkbookWithNoSheet_IsDescribedAsTheSheetRead()
    {
        _stores.Files["book.xlsx"] = Workbooks.Create(
            ("People", string.Concat(new[] { "contact" }.Concat(Emails.Split(',')).Select((value, i) => Workbooks.Row(i + 1, value)))),
            ("Notes", Workbooks.Row(1, "contact") + Workbooks.Row(2, "none")));
        await ReadAsync(File("book.xlsx"));
        await ReadAsync(File("book.xlsx") with { Sheet = "people" });

        Assert.Equal("book.xlsx#People", Assert.Single(await RowsAsync()).Name);
        Assert.Equal(string.Empty, await MaskedAsync(File("book.xlsx") with { Sheet = "Notes" }));
        Assert.Equal("contact", await MaskedAsync(File("book.xlsx") with { MaxRows = 1 }));
    }

    [Fact]
    public async Task RenameAsync_TheTagsGoAlongAndTheOldNameKeepsNone()
    {
        await ReadAsync(People);
        await using (var scope = _host.CreateScope())
        {
            await SourceDescriptionStore.RenameAsync(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>(), "hr-db", "Staff", Token);
        }

        var store = _host.Services.GetRequiredService<SourceDescriptionStore>();
        Assert.Empty(await store.FindAsync(_host.WorkspaceId, "HR-DB", ["PEOPLE"], Token));
        var moved = Assert.Single(await store.FindAsync(_host.WorkspaceId, "STAFF", ["PEOPLE"], Token));
        Assert.Equal(("Staff", "contact"), (moved.SourceName, Assert.Single(SourceDescriptionStore.TagsOf(moved))));
    }

    [Fact]
    public async Task ReadAsync_ACallerThatLabelsItself_TakesNoTagsAndDescribesNothing()
    {
        await ReadAsync(People);

        Assert.Equal(string.Empty, await MaskedAsync(People with { TagByHints = false }));
        await ReadAsync(File("hr/people.csv") with { TagByHints = false });
        Assert.Single(await RowsAsync());
    }

    [Fact]
    public async Task ReadAsync_TheTagsCantBeRead_Fails()
    {
        await ExecuteAsync("DROP TABLE SourceDescriptions");

        await Assert.ThrowsAsync<SqliteException>(() => ReadAsync(People));
    }

    [Fact]
    public async Task ReadAsync_TheDescriptionCantBeKept_StillGivesTheRows()
    {
        await ExecuteAsync("CREATE TRIGGER no_more BEFORE INSERT ON SourceDescriptions BEGIN SELECT RAISE(ABORT, 'full'); END");

        Assert.Equal("contact", await MaskedAsync(People));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task ReadAsync_ManyFirstReadsAtOnce_LeaveOneDescriptionWithAllTags()
    {
        await Task.WhenAll(Enumerable.Range(1, 6).Select(rows => ReadAsync(People with { MaxRows = rows })));

        Assert.Equal(["contact"], SourceDescriptionStore.TagsOf(Assert.Single(await RowsAsync())));
    }

    [Fact]
    public async Task ReadAsync_AnotherWorkspace_SharesNothing()
    {
        await ReadAsync(People);
        var store = _host.Services.GetRequiredService<SourceDescriptionStore>();

        Assert.Empty(await store.FindAsync(Guid.NewGuid(), "HR-DB", ["PEOPLE"], Token));
        Assert.Single(await store.FindAsync(_host.WorkspaceId, "HR-DB", ["PEOPLE"], Token));
    }

    [Fact]
    public async Task StampAsync_ATagWasAdded_IsAnotherText()
    {
        var store = _host.Services.GetRequiredService<SourceDescriptionStore>();
        _stores.Files["plain.csv"] = Encoding.UTF8.GetBytes("a,b\n1,2\n");
        await ReadAsync(File("plain.csv"));
        var none = await store.StampAsync(_host.WorkspaceId, "Data", "plain.csv", Token);
        var before = await store.StampAsync(_host.WorkspaceId, "Data", "hr/people.csv", Token);
        await ReadAsync(File("hr/people.csv"));

        Assert.Equal((string.Empty, string.Empty), (none, before));
        Assert.NotEmpty(await store.StampAsync(_host.WorkspaceId, "data", "/hr\\people.csv", Token));
    }

    private static DataTableQuery People => new() { Connection = new("hr-db"), Table = "People" };

    private static DataTableQuery File(string path) => new() { Store = "Data", Path = path };

    private static string Rows(Func<string, string> row) => string.Concat(Emails.Split(',').Select(row));

    private static byte[] Csv(string name) => Encoding.UTF8.GetBytes($"{name},city\n{Rows(email => $"{email},Lima\n")}");

    private static byte[] Database(string columns)
    {
        var insert = columns.Contains("contact", StringComparison.Ordinal)
            ? Rows(email => $"INSERT INTO People (contact, \"Order No\") VALUES ('{email}', 1);")
            : "INSERT INTO People (\"Order No\") VALUES (1);";
        return InvoicesDb.Create($"""
            CREATE TABLE Orders (id INTEGER PRIMARY KEY);
            INSERT INTO Orders VALUES (1);
            CREATE TABLE People (id INTEGER PRIMARY KEY, {columns}, "Order No" INTEGER NOT NULL REFERENCES Orders(id));
            {insert}
            """);
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    private async Task<string> MaskedAsync(DataTableQuery query) =>
        string.Join(',', (await ReadAsync(query)).Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name));

    private async Task<List<SourceDescription>> RowsAsync()
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().SourceDescriptions.AsNoTracking().ToListAsync(Token);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(_host.Services.GetRequiredService<IOptions<StorageOptions>>().Value.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    private sealed class FakeOntologies : IOntologies
    {
        private readonly Dictionary<string, OntologyDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string name, string yaml) => _documents[name] = OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document!;

        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) => Task.FromResult(_documents.GetValueOrDefault(name));
    }
}
