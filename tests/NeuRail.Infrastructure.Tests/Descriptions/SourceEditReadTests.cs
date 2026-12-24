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
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Tables;
using NeuRail.Infrastructure.Tests.Tables;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>
/// What people say about a source changes its reads (R6.8, R6.9, M20): a column marked Confidential is masked everywhere, one
/// whose tag was lowered shows, and only that one. In <c>Employees</c>, <c>Email</c>, <c>Salary</c> and <c>contact</c> are tagged.
/// </summary>
public sealed class SourceEditReadTests : IAsyncLifetime
{
    private readonly ByteStores _stores = new();
    private readonly Ontologies _ontologies = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DataTableQuery Employees => new() { Connection = new("hr-db"), Table = "Employees" };

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores).AddScoped<IOntologies>(_ => _ontologies));
        _stores.Files["hr.db"] = Database("contact TEXT");
        _stores.Files["pay.csv"] = Encoding.UTF8.GetBytes("salary,city\n10,Lima\n20,Oslo\n");
        _stores.Files["book.xlsx"] = Workbooks.Create(
            ("Pay", Workbooks.Row(1, "salary", "city") + Workbooks.Row(2, 10, "Lima")), ("Old", Workbooks.Row(1, "salary", "city") + Workbooks.Row(2, 30, "Oslo")));
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = "Data", Kind = DocumentStoreKind.Local, Root = "Documents", Folder = "hr" });
        await db.SaveChangesAsync(Token);
        Assert.Empty((await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(Credential("hr-db", "hr.db"), new AuditActor("user-1"), Token)).Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task WholeRead_Lowered_Shows()
    {
        Assert.Equal("Email,Salary,contact", await MaskedAsync(Employees));

        await SayAsync("hr-db", "Employees", Lower("Email"), Lower("contact"));

        Assert.Equal("Salary", await MaskedAsync(Employees));
        Assert.Equal("Salary", await MaskedAsync(Employees with { Table = "main.employees" }));
        Assert.Empty(await IssuesAsync(Employees));
        Assert.Equal("id,name,Email,Salary,contact", await MaskedAsync(Employees with { Floor = Sensitivity.Confidential }));
    }

    [Fact]
    public async Task WholeRead_KindChanged_ShowsAndReminds()
    {
        await SayAsync("hr-db", "Employees", Lower("contact"));
        _stores.Files["hr.db"] = Database("contact INTEGER");

        Assert.Equal("Email,Salary", await MaskedAsync(Employees));
        var issue = Assert.Single(await IssuesAsync(Employees));
        Assert.Equal((IssueCodes.SourceChangedSinceReview, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Contains("contact was text and is a whole number", issue.Message, StringComparison.Ordinal);

        _stores.Files["hr.db"] = Database("contact TEXT");
        Assert.Empty(await IssuesAsync(Employees));
    }

    [Fact]
    public async Task WholeRead_LoweredColumnIsGone_Reminds()
    {
        await SayAsync("hr-db", "Employees", Lower("contact"));
        _stores.Files["hr.db"] = Database("phone_no TEXT");

        Assert.Equal("Email,Salary,phone_no", await MaskedAsync(Employees));
        Assert.Contains("contact is gone", Assert.Single(await IssuesAsync(Employees)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("contact INTEGER")]
    [InlineData("phone_no TEXT")]
    public async Task WholeRead_ChangeAccepted_RemindsNoMoreUntilTheNextOne(string changed)
    {
        await SayAsync("hr-db", "Employees", Lower("contact"));
        _stores.Files["hr.db"] = Database(changed);
        Assert.Single(await IssuesAsync(Employees));

        await SayAsync("hr-db", "Employees", Lower("contact"));

        Assert.Empty(await IssuesAsync(Employees));
        Assert.Empty(await IssuesAsync(Employees));
        _stores.Files["hr.db"] = Database("contact DATE");
        Assert.Single(await IssuesAsync(Employees));
    }

    [Fact]
    public async Task WholeRead_PlaceChanged_ShowsAndReminds()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));
        _stores.Files["live.db"] = Database("contact TEXT");
        await using (var scope = _host.CreateScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<CredentialService>();
            var id = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Credentials.Select(row => row.Id).SingleAsync(Token);
            Assert.Empty((await credentials.UpdateAsync(id, Credential("hr-db", "live.db"), new AuditActor("user-1"), Token))!.Problems);
        }

        Assert.Equal("Salary,contact", await MaskedAsync(Employees));
        Assert.Contains("another place", Assert.Single(await IssuesAsync(Employees)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SELECT Email FROM Employees", "")]
    [InlineData("SELECT e.Email AS x, e.id FROM Employees AS e WHERE e.Salary > 1 ORDER BY e.id LIMIT 5", "")]
    [InlineData("SELECT main.Employees.\"email\" mail FROM main.Employees", "")]
    [InlineData("SELECT DISTINCT Email, Salary FROM Employees", "Salary")]
    [InlineData("SELECT * FROM Employees", "Salary,contact")]
    [InlineData("SELECT e.* FROM Employees e", "Salary,contact")]
    [InlineData("SELECT Email AS salary FROM Employees", "")]
    [InlineData("SELECT e.Email FROM Employees e JOIN Customers c ON c.id = e.id", "")]
    [InlineData("SELECT o.id, e.Email FROM Orders o LEFT JOIN Employees e ON e.id = o.id, Orders p", "")]
    public async Task Select_AColumnAsItIs_Shows(string sql, string masked) => Assert.Equal(masked, await SelectAsync(sql));

    [Theory]
    [InlineData("SELECT lower(Email) AS x FROM Employees", "x")]
    [InlineData("SELECT Email || '' AS x FROM Employees", "x")]
    [InlineData("SELECT Salary AS Email FROM Employees", "Email")]
    [InlineData("SELECT Salary Email FROM Employees", "Email")]
    [InlineData("SELECT c.email FROM Employees e JOIN Customers c ON c.id = e.id", "email")]
    [InlineData("SELECT Employees.Email FROM Employees option JOIN Customers Employees ON 1 = 1", "email")]
    [InlineData("SELECT Employees.Email FROM Employees window JOIN Customers Employees ON 1 = 1", "email")]
    [InlineData("SELECT v.email FROM Employees e JOIN Vendors v ON v.id = e.id", "email")]
    [InlineData("SELECT Email FROM Vendors JOIN Employees USING (id, email)", "email")]
    [InlineData("SELECT Email FROM Vendors NATURAL JOIN Employees", "email")]
    [InlineData("SELECT Email FROM (SELECT Salary AS Email FROM Employees)", "Email")]
    [InlineData("WITH Employees AS (SELECT Salary AS Email FROM main.Employees) SELECT Email FROM Employees", "Email")]
    [InlineData("SELECT Email FROM Employees UNION SELECT Salary FROM Employees", "Email")]
    [InlineData("SELECT Email FROM People", "Email")]
    [InlineData("SELECT j.value AS Email FROM Employees e, json_each(json_array(e.Salary)) j", "Email")]
    [InlineData("SELECT *, Salary AS x FROM Employees", "Email,Salary,contact,x")]
    [InlineData("SELECT * FROM Employees e JOIN Orders o ON o.id = e.id", "Email,Salary,contact")]
    [InlineData("SELECT x.Email FROM Employees e", null)]
    public async Task Select_AnythingElse_KeepsItsMask(string sql, string? masked)
    {
        if (masked is null)
        {
            await Assert.ThrowsAsync<WidgetException>(() => SelectAsync(sql));
            return;
        }

        Assert.Equal(masked, await SelectAsync(sql));
    }

    [Fact]
    public async Task WholeRead_FileWrittenInAnotherCase_IsMaskedAndSaysWhy()
    {
        await SayAsync("$store:Data", "pay.csv", Lower("salary"));

        Assert.Equal(string.Empty, await MaskedAsync(File("/pay.csv")));
        Assert.Equal("salary", await MaskedAsync(File("Pay.csv")));
        Assert.Contains("salary is the column", Assert.Single(await IssuesAsync(File("Pay.csv"))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WholeRead_Sheet_OnlyTheOneThatWasLoweredShows()
    {
        await SayAsync("$store:Data", "book.xlsx#Pay", Lower("salary"));

        Assert.Equal(string.Empty, await MaskedAsync(File("book.xlsx")));
        Assert.Equal(string.Empty, await MaskedAsync(File("book.xlsx") with { Sheet = "pay" }));
        Assert.Equal("salary", await MaskedAsync(File("book.xlsx") with { Sheet = "Old" }));
    }

    [Fact]
    public async Task Raised_IsMaskedInEveryRead()
    {
        await SayAsync("hr-db", "Employees", ("name", new ColumnEdit { Label = Sensitivity.Confidential }));
        _ontologies.Add("Hr", """
            name: Hr
            classes:
              Employee:
                slots: [id, name]
                annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
            slots:
              id: { identifier: true, range: integer }
              name:
                annotations: { neurail.sensitivity: public }
            """);

        Assert.Contains("name", await MaskedAsync(Employees), StringComparison.Ordinal);
        Assert.Equal("name", await MaskedAsync(Employees with { Ontology = "Hr" }));
        Assert.Equal("x", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT name AS x, id FROM Employees", Ontology = "Hr" }));
        Assert.Equal("x", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT name AS x, id FROM Employees" }));

        // Peek and Check on data label the columns themselves.
        Assert.Equal("name", await MaskedAsync(Employees with { TagByHints = false }));
        await using var scope = _host.CreateScope();
        var peek = await scope.ServiceProvider.GetRequiredService<IOntologySampleChecker>().PeekAsync((await _ontologies.FindAsync("Hr", Token))!, "Employee", Token);
        Assert.Equal(OntologyPeekCell.Mask, peek.Rows[0].Single(cell => cell.Detail == "name").Value);
    }

    [Fact]
    public async Task Lowered_UnderANamedOntology_ChangesNothing()
    {
        _ontologies.Add("Hr", """
            name: Hr
            classes:
              Employee:
                slots: [id, Email]
                annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
            slots:
              id: { identifier: true, range: integer }
              Email: {}
            """);
        await SayAsync("hr-db", "Employees", Lower("Email"));

        Assert.Equal("Email", await MaskedAsync(Employees with { Ontology = "Hr" }));
        Assert.Equal("Email", await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT Email FROM Employees", Ontology = "Hr" }));
    }

    [Fact]
    public async Task EditsCantBeRead_RunFails()
    {
        await using (var connection = new SqliteConnection(_host.Services.GetRequiredService<IOptions<StorageOptions>>().Value.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE SourceEdits";
            await command.ExecuteNonQueryAsync(Token);
        }

        await Assert.ThrowsAsync<SqliteException>(() => ReadAsync(Employees));
    }

    [Fact]
    public async Task Stamp_ATagIsLoweredOrRaised_IsAnotherText()
    {
        var store = _host.Services.GetRequiredService<SourceDescriptionStore>();
        var before = await store.StampAsync(_host.WorkspaceId, "Data", "pay.csv", Token);
        await SayAsync("$store:Data", "pay.csv", Lower("salary"));
        var lowered = await store.StampAsync(_host.WorkspaceId, "Data", "pay.csv", Token);
        await SayAsync("$store:Data", "pay.csv", ("salary", new ColumnEdit { Label = Sensitivity.Confidential }));

        // Accepting what the source is now is another text too, so a kept reminder isn't given again.
        await SayAsync("$store:Data", "pay.csv", Lower("salary"));
        Assert.Equal(lowered, await store.StampAsync(_host.WorkspaceId, "Data", "pay.csv", Token));
        _stores.Files["pay.csv"] = Encoding.UTF8.GetBytes("salary,city\nten,Lima\ntwenty,Oslo\n");
        await SayAsync("$store:Data", "pay.csv", Lower("salary"));
        Assert.NotEqual(lowered, await store.StampAsync(_host.WorkspaceId, "Data", "pay.csv", Token));
        await SayAsync("$store:Data", "pay.csv", ("salary", new ColumnEdit { Label = Sensitivity.Confidential }));

        Assert.Equal(3, new[] { before, lowered, await store.StampAsync(_host.WorkspaceId, "Data", "pay.csv", Token) }.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task CredentialRenamedThenDeleted_EditsMoveThenGo()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));
        Guid id;
        await using (var scope = _host.CreateScope())
        {
            id = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Credentials.Select(row => row.Id).SingleAsync(Token);
            await scope.ServiceProvider.GetRequiredService<CredentialService>().UpdateAsync(id, Credential("staff", "hr.db"), new AuditActor("user-1"), Token);
        }

        Assert.Equal("Salary,contact", await MaskedAsync(Employees with { Connection = new("staff") }));
        Assert.Empty(await IssuesAsync(Employees with { Connection = new("staff") }));

        await using (var scope = _host.CreateScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<CredentialService>();
            await credentials.DeleteAsync(id, new AuditActor("user-1"), Token);
            await credentials.CreateAsync(Credential("staff", "hr.db"), new AuditActor("user-1"), Token);
        }

        Assert.Equal("Email,Salary,contact", await MaskedAsync(Employees with { Connection = new("staff") }));
    }

    [Fact]
    public async Task CredentialMadeByAnOldName_StartsMasked()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var credentials = scope.ServiceProvider.GetRequiredService<CredentialService>();

        // One that is gone without its edits, as after a save that came just behind its deletion.
        await db.Credentials.ExecuteDeleteAsync(Token);
        Assert.Empty((await credentials.CreateAsync(Credential("hr-db", "hr.db"), new AuditActor("user-1"), Token)).Problems);

        Assert.Equal("Email,Salary,contact", await MaskedAsync(Employees));
    }

    [Fact]
    public async Task CredentialNamedAsAnotherReads_IsRefused()
    {
        await using var scope = _host.CreateScope();
        var credentials = scope.ServiceProvider.GetRequiredService<CredentialService>();

        // What is known of a source is found by a key that takes these for one name.
        Assert.Empty((await credentials.CreateAsync(Credential("HR2", "hr.db"), new AuditActor("user-1"), Token)).Problems);
        Assert.Equal("name", Assert.Single((await credentials.CreateAsync(Credential("x $store:Data", "hr.db"), new AuditActor("user-1"), Token)).Problems).Field);
        Assert.Equal("name", Assert.Single((await credentials.CreateAsync(Credential("HR²", "hr.db"), new AuditActor("user-1"), Token)).Problems).Field);
    }

    [Fact]
    public async Task Select_ATableNamedTheSameButForASpace_IsMasked()
    {
        _stores.Files["hr.db"] = InvoicesDb.Create("CREATE TABLE Employees (Email TEXT); CREATE TABLE \" Employees\" (Email TEXT); INSERT INTO \" Employees\" VALUES ('di@example.com');");

        Assert.Equal("Email", await SelectAsync("SELECT Email FROM \" Employees\""));
        Assert.Equal(string.Empty, await MaskedAsync(Employees));
    }

    [Fact]
    public async Task TwoCredentialsWhoseNamesReadAlike_ALoweredTagHoldsForItsOwn()
    {
        await SayAsync("hr-db", "Employees", Lower("Email"));
        await using (var scope = _host.CreateScope())
        {
            // As two made before such names were refused.
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            await db.Credentials.ExecuteUpdateAsync(set => set.SetProperty(row => row.Name, "ｈr-db"), Token);
        }

        Assert.Equal("Email,Salary,contact", await MaskedAsync(Employees with { Connection = new("ｈr-db") }));
    }

    [Fact]
    public async Task TwoFilesOfOneNameInAnotherCase_ALoweredTagHoldsForItsOwn()
    {
        await SayAsync("$store:Data", "pay.csv", Lower("salary"), ("city", new ColumnEdit { Label = Sensitivity.Confidential }));
        var describer = _host.Services.CreateScope().ServiceProvider.GetRequiredService<SourceDescriber>();

        var own = await describer.OpenFileAsync(_host.WorkspaceId, "$store:Data", "pay.csv", Token);
        var other = await describer.OpenFileAsync(_host.WorkspaceId, "$store:Data", "Pay.csv", Token);

        Assert.Equal([Sensitivity.Internal, Sensitivity.Confidential], Labels(own));
        Assert.Equal([Sensitivity.Confidential, Sensitivity.Confidential], Labels(other));

        static IEnumerable<Sensitivity> Labels(SourceDescriptions described) =>
            described.Document.Classes.Single() is var (thing, its) ? its.Slots.Select(slot => OntologySensitivity.Of(slot, described.Document.SlotOf(thing, slot)!)) : [];
    }

    private static (string Column, ColumnEdit Edit) Lower(string column) => (column, new ColumnEdit { Label = Sensitivity.Internal, From = Sensitivity.Confidential, Reason = "only test data" });

    private static DataTableQuery File(string path) => new() { Store = "Data", Path = path };

    private static CredentialInput Credential(string name, string path) =>
        new(name, "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = path }, new Dictionary<string, string?>());

    private static byte[] Database(string column) => InvoicesDb.Create($"""
        CREATE TABLE Employees (id INTEGER PRIMARY KEY, name TEXT, Email TEXT, Salary NUMERIC, {column});
        INSERT INTO Employees VALUES (1, 'Ana', 'ana@example.com', 10, 'ana@example.com'), (2, 'Bo', 'bo@example.com', 20, 'bo@example.com'), (3, 'Cy', 'cy@example.com', 30, 'cy@example.com');
        CREATE TABLE Orders (id INTEGER PRIMARY KEY);
        INSERT INTO Orders VALUES (1);
        CREATE TABLE Customers (id INTEGER PRIMARY KEY, email TEXT);
        INSERT INTO Customers VALUES (1, 'di@example.com');
        CREATE TABLE Vendors (id INTEGER PRIMARY KEY, raw TEXT, email TEXT GENERATED ALWAYS AS (raw));
        INSERT INTO Vendors (id, raw) VALUES (1, 'ed@example.com');
        CREATE VIEW People AS SELECT Salary AS Email FROM Employees;
        """);

    private async Task<string> SelectAsync(string sql)
    {
        await ReadAsync(Employees);
        await SayAsync("hr-db", "Employees", Lower("Email"));
        return await MaskedAsync(new DataTableQuery { Connection = new("hr-db"), Sql = sql });
    }

    // As a save does: on the structure and in the place the source has now.
    private async Task SayAsync(string source, string name, params (string Column, ColumnEdit Edit)[] edits)
    {
        await using var scope = _host.CreateScope();
        var tables = scope.ServiceProvider.GetRequiredService<DataTableSource>();
        var structure = source.StartsWith('$') ? (await tables.LookAsync(source, name, Token)).Structure
            : (await tables.StructuresAsync(source, Token)).Structures.Single(each => each.Name == name);
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var known = await SourceEditStore.FindAsync(db, structure.Key.Source, [structure.Key.Table], Token);
        var said = new SourceEdits
        {
            Columns = edits.ToDictionary(each => each.Column, each => each.Edit, StringComparer.Ordinal),
        };
        Assert.True(await SourceEditStore.PutAsync(db, structure, said.Reviewed(structure, await tables.PlaceOfAsync(source, Token)), known.FirstOrDefault(each => each.Object == structure.Object)?.Version ?? 0, "ada", DateTime.UtcNow, Token));
        await db.SaveChangesAsync(Token);
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    private async Task<string> MaskedAsync(DataTableQuery query) =>
        string.Join(',', (await ReadAsync(query)).Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name));

    private async Task<List<ValidationIssue>> IssuesAsync(DataTableQuery query)
    {
        var issues = new List<ValidationIssue>();
        await ReadAsync(query with { Report = issues.Add });
        return issues;
    }

    private sealed class Ontologies : IOntologies
    {
        private readonly Dictionary<string, OntologyDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string name, string yaml) => _documents[name] = OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document!;

        public Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken) => Task.FromResult(_documents.GetValueOrDefault(name));
    }
}
