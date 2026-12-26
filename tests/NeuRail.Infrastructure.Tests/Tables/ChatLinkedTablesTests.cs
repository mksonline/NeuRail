using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// Chat over the real table source (R9.1, R9.2): of two tables on one connection, two sheets of one workbook and two files
/// of one store, only the linked one is asked for, opened and told to the model, and the answer says what wasn't read.
/// </summary>
public sealed class ChatLinkedTablesTests : IAsyncLifetime
{
    private const string Hr = """
        name: Hr
        classes:
          Employee:
            slots: [id, name]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
          Salary:
            slots: [id, employee, amount]
            annotations: { neurail.source: hr-db, neurail.table: Salaries, neurail.status: confirmed }
          Rota:
            slots: [day, who]
            annotations: { neurail.source: "$store:Data", neurail.table: "book.xlsx#Rota", neurail.status: confirmed }
          Review:
            slots: [who, score]
            annotations: { neurail.source: "$store:Data", neurail.table: "book.xlsx#Reviews", neurail.status: confirmed }
          Badge:
            slots: [who, door]
            annotations: { neurail.source: "$store:Data", neurail.table: badges.csv, neurail.status: confirmed }
          Bonus:
            slots: [who, bonus]
            annotations: { neurail.source: "$store:Data", neurail.table: bonus.csv, neurail.status: confirmed }
        slots:
          id: { identifier: true, range: integer }
          name: {}
          employee: { range: Employee, annotations: { neurail.column: employee_id, neurail.status: confirmed } }
          amount: { range: integer, annotations: { neurail.sensitivity: confidential } }
          day: {}
          who: {}
          score: { range: integer }
          door: {}
          bonus: { range: integer }
        """;

    private static readonly OntologyDocument Document = OntologySerializer.Read(Hr).Document!;

    private readonly OpenedStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores));
        _stores.Files["hr.db"] = InvoicesDb.Create("""
            CREATE TABLE Employees (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO Employees VALUES (1, 'Ana'), (2, 'Bo');
            CREATE TABLE Salaries (id INTEGER PRIMARY KEY, employee_id INTEGER, amount INTEGER);
            INSERT INTO Salaries VALUES (1, 1, 91234), (2, 2, 87654);
            """);
        _stores.Files["book.xlsx"] = Workbooks.Create(
            ("Rota", Workbooks.Row(1, "day", "who") + Workbooks.Row(2, "Monday", "Ana")),
            ("Reviews", Workbooks.Row(1, "who", "score") + Workbooks.Row(2, "Bo", 43210)));
        _stores.Files["badges.csv"] = Encoding.UTF8.GetBytes("who,door\nAna,North\n");
        _stores.Files["bonus.csv"] = Encoding.UTF8.GetBytes("who,bonus\nBo,56789\n");
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = "Data", Kind = DocumentStoreKind.Local, Root = "Documents", Folder = "hr" });
        db.Ontologies.Add(new OntologyRecord { Id = Guid.NewGuid(), Name = "Hr", Document = Hr.ReplaceLineEndings("\n"), Format = OntologyFormat.Yaml, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(Token);
        var settings = new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" };
        var created = await scope.ServiceProvider.GetRequiredService<CredentialService>()
            .CreateAsync(new("hr-db", "database", settings, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(created.Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task TwoTablesOnOneConnection_OneLinked_TheOtherIsNeverAskedFor()
    {
        var chat = await AskAsync("List each Employee with their Salary amount.", new TableSource("hr-db", "Employees", "Hr"));

        Assert.Equal("Employees", Assert.Single(chat.Asked).Table);
        Assert.Contains("Ana", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Salaries", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("amount", chat.Told, StringComparison.Ordinal);
        Assert.DoesNotContain("employee_id", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("91234", chat.Everything, StringComparison.Ordinal);
        Assert.EndsWith("Not everything was read:\n- Salary: its table Salaries in hr-db isn't linked.", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoTablesOnOneConnection_BothLinked_ReadsBothWithConfidentialValuesMasked()
    {
        var chat = await AskAsync(
            "List each Employee with their Salary amount.",
            new TableSource("hr-db", "Employees", "Hr"),
            new TableSource("hr-db", "Salaries", "Hr"));

        Assert.Equal(["Employees", "Salaries"], chat.Asked.Select(query => query.Table));
        Assert.Contains("<data thing=\"Salary\">", chat.Sent, StringComparison.Ordinal);
        Assert.Contains(SensitivityHints.Mask, chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("91234", chat.Everything, StringComparison.Ordinal);
        Assert.DoesNotContain("Not everything was read", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASelectLinked_ReadsItsResult_AndNoTableOfTheDatabase()
    {
        var select = new TableSource("hr-db", null, null) { Query = new QueryText("SELECT name FROM Employees WHERE id = @p1") { Parameters = new Dictionary<string, object?> { ["p1"] = 2m } } };

        var chat = await AskAsync("Who is it, and what is their Salary amount?", select);

        var asked = Assert.Single(chat.Asked);
        Assert.Null(asked.Table);
        Assert.Contains("Bo", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Ana", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("87654", chat.Everything, StringComparison.Ordinal);
        Assert.Contains("Salary: its table Salaries in hr-db isn't linked.", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoSheetsOfOneWorkbook_OneLinked_TheOtherIsNeverRead()
    {
        var chat = await AskAsync("Show the Rota and each Review score.", new TableSource("$store:Data", "book.xlsx#Rota", "Hr"));

        Assert.Equal("Rota", Assert.Single(chat.Asked).Sheet);
        Assert.Contains("Monday", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("score", chat.Told, StringComparison.Ordinal);
        Assert.DoesNotContain("43210", chat.Everything, StringComparison.Ordinal);
        Assert.Contains("Review: its table book.xlsx#Reviews in $store:Data isn't linked.", chat.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoFilesOfOneStore_OneLinked_TheOtherIsNeverOpened()
    {
        var chat = await AskAsync("Show each Badge door and each Bonus.", new TableSource("$store:Data", "badges.csv", "Hr"));

        Assert.Equal("badges.csv", Assert.Single(chat.Asked).Path);
        Assert.Equal(["badges.csv"], _stores.Opened.Distinct());
        Assert.Contains("North", chat.Sent, StringComparison.Ordinal);
        Assert.DoesNotContain("56789", chat.Everything, StringComparison.Ordinal);
        Assert.Contains("Bonus: its table bonus.csv in $store:Data isn't linked.", chat.Answer, StringComparison.Ordinal);
    }

    private Task<ChatRun> AskAsync(string question, params TableSource[] tables)
    {
        _stores.Opened.Clear();
        return ChatRun.AskAsync(_host, Document, question, tables);
    }

    /// <summary>One store's files, and which of them were opened.</summary>
    private sealed class OpenedStores : IDocumentStores
    {
        private readonly ByteStores _inner = new();

        public Dictionary<string, byte[]> Files => _inner.Files;

        public List<string> Opened { get; } = [];

        public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) => _inner.ListAsync(store, folder, cancellationToken);

        public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken)
        {
            Opened.Add(path);
            return _inner.OpenReadAsync(store, path, cancellationToken);
        }

        public Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken) => _inner.AddAsync(store, path, content, cancellationToken);
    }
}
