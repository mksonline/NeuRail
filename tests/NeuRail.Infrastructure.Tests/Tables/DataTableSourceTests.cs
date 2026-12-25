using System.Net;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Tables;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>Data Table's reads (R2.10): SQLite from a store through a database credential, CSV from a store, the SQL rule and the read-only walls.</summary>
public sealed class DataTableSourceTests : IAsyncLifetime
{
    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services
            .AddScoped<IDocumentStores>(_ => _stores)
            .AddSingleton<IHostResolver>(new FakeHostResolver(new() { ["metadata.example"] = [IPAddress.Parse("169.254.169.254")] })));
        _stores.Files["invoices.db"] = InvoicesDb.Create();
        _stores.Files["sales.csv"] = Encoding.UTF8.GetBytes("region,quarter,day,amount,won\nNorth,Q3,2026-07-01,1200.50,yes\nSouth,Q3,2026-08-15,900,no\nNorth,Q4,,300,yes\n");
        await AddCredentialAsync("Invoices", new() { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" });
        await AddCredentialAsync("Echo", null, kind: "echo");
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task ReadAsync_SqliteTable_TypesTheColumns()
    {
        var table = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = "Invoices" });

        Assert.Equal("Invoices", table.Name);
        Assert.Equal(
            [("id", ColumnType.Number), ("client", ColumnType.Text), ("amount", ColumnType.Number), ("issued", ColumnType.Date), ("paid", ColumnType.YesNo)],
            table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(4, table.Rows.Count);
        Assert.Equal([1m, "Acme", 120.5m, new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero), true], table.Rows[0]);
        Assert.Null(table.Rows[3][2]);
        Assert.False(table.Truncated);
    }

    [Fact]
    public async Task ReadAsync_CsvWithNoOntology_TagsEmailByNameAndCardNumbersByValue()
    {
        _stores.Files["people.csv"] = Encoding.UTF8.GetBytes(
            "name,email,ssn,city,reference\nAna,ana@example.com,123-45-6789,Lima,4111 1111 1111 1111\nBo,bo@example.com,987-65-4321,Oslo,5500 0000 0000 0004\nCy,cy@example.com,555-12-3456,Rome,4012 8888 8888 1881\n");

        var table = await ReadAsync(new DataTableQuery { Store = "Data", Path = "people.csv" });

        // name and city stay unlabelled; email and ssn by their names, reference by its values (R4.3, DEC-108).
        Assert.Equal(
            [("name", null), ("email", Sensitivity.Confidential), ("ssn", Sensitivity.Confidential), ("city", null), ("reference", Sensitivity.Confidential)],
            table.Columns.Select(column => (column.Name, column.Sensitivity)));
        var shown = string.Join("|", table.Rows[0].Select((cell, index) => SensitivityHints.CellText(table.Columns[index], cell)));
        Assert.Equal($"Ana|{SensitivityHints.Mask}|{SensitivityHints.Mask}|Lima|{SensitivityHints.Mask}", shown);
    }

    [Fact]
    public async Task ReadAsync_SqliteWithNoOntology_TagsEmailByNameAndCardNumbersByValue()
    {
        var table = await ReadAsync(new DataTableQuery
        {
            Connection = new("Invoices"),
            Sql = "SELECT client, 'billing@' || lower(client) || '.example' AS email, '4111 1111 1111 1111' AS reference FROM Invoices",
        });

        Assert.Equal(
            [("client", null), ("email", Sensitivity.Confidential), ("reference", Sensitivity.Confidential)],
            table.Columns.Select(column => (column.Name, column.Sensitivity)));
    }

    [Fact]
    public async Task ReadAsync_TagByHintsOff_LeavesTheColumnsToTheCaller()
    {
        _stores.Files["people.csv"] = Encoding.UTF8.GetBytes("name,email\nAna,ana@example.com\n");

        var plain = await ReadAsync(new DataTableQuery { Store = "Data", Path = "people.csv", TagByHints = false });
        var floored = await ReadAsync(new DataTableQuery { Store = "Data", Path = "people.csv", TagByHints = false, Floor = Sensitivity.Internal });

        Assert.All(plain.Columns, column => Assert.Null(column.Sensitivity));
        Assert.All(floored.Columns, column => Assert.Equal(Sensitivity.Internal, column.Sensitivity));
    }

    [Fact]
    public void ValueHinted_UnderAnOntology_KeepsTheHintForColumnsWithNoStatedLabel()
    {
        // An ontology that says nothing about "reference" doesn't unmask its card numbers; one that states a label does.
        var table = new Table(
            "orders",
            [new("item", ColumnType.Text), new("reference", ColumnType.Text), new("contact", ColumnType.Text)],
            [["Tea", "4111 1111 1111 1111", "a@x.io"], ["Mug", "5500 0000 0000 0004", "b@x.io"], ["Pot", "4012 8888 8888 1881", "c@x.io"]]);

        var result = TableLabels.ValueHinted(table, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CONTACT" });

        Assert.Equal([null, Sensitivity.Confidential, null], result.Columns.Select(column => column.Sensitivity));
        Assert.Same(table, TableLabels.ValueHinted(table, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "reference", "contact" }));
    }

    [Fact]
    public async Task ReadAsync_SqliteMisspeltColumn_SaysWhichNameIsUnknown()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = "SELECT clinet FROM Invoices" }));

        Assert.Equal("SQLite couldn't run the statement: it has no column named \"clinet\".", exception.Message);
    }

    [Fact]
    public async Task ReadAsync_SqliteFailureThatIsNotAboutTheStatementsNames_IsGenericWithAReference()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = "SELECT randomblob(5000000) AS big" }));

        // SQLite's own text ("string or blob too big") stays in the server log; the run gets a reference to it (R4.4).
        Assert.Matches("^SQLite couldn't run the statement \\(reference [0-9a-f]{8}\\)\\.$", exception.Message);
        Assert.DoesNotContain("blob", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);
    }

    [Fact]
    public async Task ReadAsync_SelectWithParameter_BindsIt()
    {
        var table = await ReadAsync(new DataTableQuery
        {
            Connection = new("Invoices"),
            Sql = "SELECT client, sum(amount) AS total FROM Invoices WHERE client = @client GROUP BY client",
            Parameters = new Dictionary<string, object?> { ["client"] = "Acme" },
            Name = "Totals",
        });

        Assert.Equal("Totals", table.Name);
        Assert.Equal(["Acme", 200.5m], Assert.Single(table.Rows));
    }

    [Fact]
    public async Task ReadAsync_RowCap_StopsAndSaysSo()
    {
        var table = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = "Invoices", MaxRows = 2 });

        Assert.Equal(2, table.Rows.Count);
        Assert.True(table.Truncated);
    }

    // R9.3: a read that stops at its cap counts the rows it leaves, so the cut is said with both numbers.
    [Fact]
    public async Task ReadAsync_RowCap_CountsTheRowsOfTheSource()
    {
        var table = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = "Invoices", MaxRows = 2 });
        var select = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = "SELECT client FROM Invoices WHERE id > @least", Parameters = new Dictionary<string, object?> { ["least"] = 1m }, MaxRows = 1 });
        var whole = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = "Invoices", MaxRows = 4 });

        Assert.Equal((4L, "2 of 4 rows"), (table.TotalRows, table.Cut));
        Assert.Equal((3L, "1 of 3 rows"), (select.TotalRows, select.Cut));
        Assert.Equal((false, null, null), (whole.Truncated, whole.TotalRows, whole.Cut));
    }

    [Theory]
    [InlineData("DELETE FROM Invoices", "FCH7401")]
    [InlineData("SELECT 1; DELETE FROM Invoices", "FCH7403")]
    [InlineData("SELECT * FROM Invoices; ATTACH DATABASE 'x.db' AS x", "FCH7403")]
    [InlineData("SELECT name FROM sqlite_master", "FCH7406")]
    [InlineData("SELECT client FROM Invoices -- WHERE paid = 0", "FCH7404")]
    public async Task ReadAsync_NotASingleRead_IsRefusedBeforeTheDatabase(string sql, string code)
    {
        var before = _stores.Files["invoices.db"].ToArray();

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = sql }));

        Assert.StartsWith(code + ":", exception.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(exception.Recommendation));
        Assert.Equal(before, _stores.Files["invoices.db"]);
    }

    [Fact]
    public async Task ReadAsync_HostileValueAsAParameter_MatchesNothing()
    {
        var table = await ReadAsync(new DataTableQuery
        {
            Connection = new("Invoices"),
            Sql = "SELECT client, amount FROM Invoices WHERE client = @p1",
            Parameters = new Dictionary<string, object?> { ["p1"] = "x' OR 1=1 --" },
        });

        Assert.Empty(table.Rows);
    }

    [Fact]
    public void Bind_SqlServerCommand_AddsNamedParametersAndLeavesTheTextAlone()
    {
        using var command = new Microsoft.Data.SqlClient.SqlCommand("SELECT client FROM Invoices WHERE client = @p1 AND paid = @p2");

        DataTableSource.Bind(command, new Dictionary<string, object?> { ["p1"] = "x' OR 1=1 --", ["@p2"] = null });

        Assert.Equal("SELECT client FROM Invoices WHERE client = @p1 AND paid = @p2", command.CommandText);
        Assert.Equal(
            [("@p1", (object)"x' OR 1=1 --"), ("@p2", DBNull.Value)],
            command.Parameters.Cast<Microsoft.Data.SqlClient.SqlParameter>().Select(parameter => (parameter.ParameterName, parameter.Value)));
    }

    [Theory]
    [InlineData("DELETE FROM Invoices")]
    [InlineData("CREATE TABLE x (a)")]
    public async Task ReadAsync_WriteTheRuleMissed_IsRefusedByTheReadOnlyConnection(string sql)
    {
        await using var host = await TestHost.StartAsync(services => services
            .AddScoped<IDocumentStores>(_ => _stores)
            .RemoveAll<IQueryDialect>()
            .AddSingleton<IQueryDialect>(new LetEverythingThrough()));
        await AddCredentialAsync(host, "Invoices", new() { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" });
        var before = _stores.Files["invoices.db"].ToArray();

        await using var scope = host.CreateScope();
        var exception = await Assert.ThrowsAsync<WidgetException>(() =>
            scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = sql }, Token));

        Assert.StartsWith("SQLite couldn't run the statement", exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, _stores.Files["invoices.db"]);
    }

    [Fact]
    public async Task ReadAsync_SqliteStatementThatNeverEnds_IsInterruptedAtTheTimeLimit()
    {
        var query = new DataTableQuery
        {
            Connection = new("Invoices"),
            Sql = "WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c) SELECT count(*) FROM c",
            Timeout = TimeSpan.FromSeconds(1),
        };

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(query));

        Assert.StartsWith("Reading the table took longer than 1 seconds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_SqliteValueLargerThanTheLimit_FailsInsteadOfFillingMemory()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = "SELECT randomblob(5000000) AS big" }));

        Assert.StartsWith("SQLite couldn't run the statement", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_LongTextAndBinaryCells_AreCutAndNamed()
    {
        var table = await ReadAsync(new DataTableQuery { Connection = new("Invoices"), Sql = "SELECT replace(hex(zeroblob(5000)), '0', 'a') AS long, zeroblob(10) AS raw" });

        var row = Assert.Single(table.Rows);
        Assert.Equal(TableLimits.MaxCellLength, ((string)row[0]!).Length);
        Assert.Equal("(binary data)", row[1]);
    }

    [Fact]
    public async Task ReadAsync_Parameters_AreBoundByName()
    {
        var query = new DataTableQuery
        {
            Connection = new("Invoices"),
            Sql = "SELECT @client AS client, @none AS none, @since AS since, @count AS count",
            Parameters = new Dictionary<string, object?>
            {
                ["client"] = "Acme",
                ["@none"] = null,
                ["since"] = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                ["count"] = 3,
            },
        };

        var row = Assert.Single((await ReadAsync(query)).Rows);

        Assert.Equal("Acme", row[0]);
        Assert.Null(row[1]);
        Assert.Equal("3", Table.CellText(row[3]));
    }

    [Fact]
    public async Task ReadAsync_EmptyCsv_SaysItHasNoRows()
    {
        _stores.Files["empty.csv"] = [];

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "$store:Data", Path = "empty.csv" }));

        Assert.Contains("has no rows", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_TableAndSelect_IsRefused() =>
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = "Invoices", Sql = "SELECT 1" }));

    [Theory]
    [InlineData("Invoices\"; DROP TABLE x; --")]
    [InlineData("a.b.c")]
    [InlineData("")]
    public async Task ReadAsync_BadTableName_IsRefused(string name) =>
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Invoices"), Table = name }));

    [Fact]
    public async Task ReadAsync_MissingCredential_SaysSo()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Nope"), Table = "t" }));

        Assert.Contains("no credential named \"Nope\"", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_ModelCredential_IsNotADatabase()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Echo"), Table = "t" }));

        Assert.Contains("isn't a database credential", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_SqliteFileChangedOutsideTheApi_IsRefused()
    {
        await AddCredentialAsync("Notes", new() { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" });
        await using (var scope = _host.CreateScope())
        {
            // A row changed outside the API: opening the credential checks its values again.
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Data.NeuRailDbContext>();
            var row = db.Credentials.Single(credential => credential.Name == "Notes");
            row.Settings = row.Settings!.Replace("invoices.db", "notes.md", StringComparison.Ordinal);
            await db.SaveChangesAsync(Token);
        }

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Notes"), Table = "t" }));

        Assert.Contains("can't be used", exception.Message, StringComparison.Ordinal);
        Assert.Contains(".db, .sqlite, .sqlite3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_Csv_InfersTheTypes()
    {
        var table = await ReadAsync(new DataTableQuery { Store = "Data", Path = "sales.csv" });

        Assert.Equal("sales", table.Name);
        Assert.Equal(
            [("region", ColumnType.Text), ("quarter", ColumnType.Text), ("day", ColumnType.Date), ("amount", ColumnType.Number), ("won", ColumnType.YesNo)],
            table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(["North", "Q4", null, 300m, true], table.Rows[2]);
    }

    [Fact]
    public async Task ReadAsync_Sheet_TypesAndTagsItsColumnsAsACsvs()
    {
        _stores.Files["book.xlsx"] = Workbooks.Create(
            ("Sales", Workbooks.Row(1, "region")),
            ("People", Workbooks.Row(1, "name", "email", "reference") + Workbooks.Row(2, "Ana", "ana@example.com", "4111 1111 1111 1111") + Workbooks.Row(3, "Bo", "bo@example.com", "5500 0000 0000 0004") + Workbooks.Row(4, "Cy", "cy@example.com", "4012 8888 8888 1881") + Workbooks.Row(5, "Di", "di@example.com", "4111 1111 1111 1111")));

        var table = await ReadAsync(new DataTableQuery { Store = "$store:Data", Path = "\\book.xlsx", Sheet = "people", MaxRows = 3 });

        Assert.Equal(("People", 3, true), (table.Name, table.Rows.Count, table.Truncated));
        Assert.Equal("3 of 4 rows", table.Cut);
        Assert.Equal([("name", null), ("email", Sensitivity.Confidential), ("reference", Sensitivity.Confidential)], table.Columns.Select(column => (column.Name, column.Sensitivity)));
    }

    [Fact]
    public async Task ReadAsync_SheetWithNoSavedValues_ReportsTheCellsAndNoValue()
    {
        _stores.Files["book.xlsx"] = Workbooks.Create(("Sales", Workbooks.Row(1, "region", "secret") + "<row r=\"2\"><c r=\"A2\"><f>CONCAT(\"sesame\")</f></c><c r=\"B2\"><v>1</v></c></row>"));
        var reported = new List<ValidationIssue>();

        var table = await ReadAsync(new DataTableQuery { Store = "Data", Path = "book.xlsx", Report = reported.Add });
        await ReadAsync(new DataTableQuery { Store = "Data", Path = "book.xlsx" });

        Assert.Null(table.Rows[0][0]);
        var issue = Assert.Single(reported);
        Assert.Equal((IssueCodes.CellsWithoutValue, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Equal("1 cell of the sheet \"Sales\" of \"book.xlsx\" was read as empty: A2. Each holds an error or a formula with no saved value.", issue.Message);
        Assert.DoesNotContain("sesame", issue.Message + issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_SheetWithAMergedHeader_IsRefusedWithAdvice()
    {
        _stores.Files["book.xlsx"] = Workbooks.Create(("Sales", $"<sheetData>{Workbooks.Row(1, "Client", null)}{Workbooks.Row(2, "id", "name")}</sheetData><mergeCells><mergeCell ref=\"A1:B1\"/></mergeCells>"));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "Data", Path = "book.xlsx" }));

        Assert.Contains("has merged cells", exception.Message, StringComparison.Ordinal);
        Assert.Equal(TableFileReader.HeaderAdvice, exception.Recommendation);
    }

    [Theory]
    [InlineData("old.xls")]
    [InlineData("macros.xlsm")]
    public async Task ReadAsync_OtherExcelFiles_AreRefused(string path)
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "Data", Path = path }));

        Assert.Equal(($"\"{path}\" isn't a CSV or .xlsx file.", "Pick a file ending in .csv, .tsv, .xlsx."), (exception.Message, exception.Recommendation));
    }

    [Fact]
    public async Task ReadAsync_CsvRowCap_StopsAndSaysSo()
    {
        var table = await ReadAsync(new DataTableQuery { Store = "$store:Data", Path = "sales.csv", MaxRows = 1 });

        Assert.Single(table.Rows);
        Assert.True(table.Truncated);
        Assert.Equal("1 of 3 rows", table.Cut);
    }

    [Theory]
    [InlineData("notes.md")]
    [InlineData("")]
    public async Task ReadAsync_CsvPathNotACsvFile_IsRefused(string path) =>
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "Data", Path = path }));

    [Fact]
    public async Task ReadAsync_FileOverTheStoreLimit_IsRefused()
    {
        await using var host = await TestHost.StartAsync(services => services
            .AddScoped<IDocumentStores>(_ => _stores)
            .Configure<DocumentStoreOptions>(options => options.MaxFileBytes = 10));
        await using var scope = host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(() =>
            scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(new DataTableQuery { Store = "Data", Path = "sales.csv" }, Token));

        Assert.Contains("is larger than", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_SqlServerAtABlockedAddress_IsRefusedBeforeConnecting()
    {
        await AddCredentialAsync("Server", new() { ["engine"] = "sqlserver" }, new() { ["connectionString"] = "Server=metadata.example;Database=x;User ID=u;Password=p" });

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Server"), Table = "t" }));

        Assert.Contains("metadata.example", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Statement_TableName_IsQuotedForTheEngine()
    {
        Assert.Equal("SELECT * FROM \"main\".\"Invoices\"", DataTableSource.Statement(new DataTableQuery { Table = "main.Invoices" }, Engines.Sqlite));
        Assert.Equal("SELECT * FROM [dbo].[Invoices]", DataTableSource.Statement(new DataTableQuery { Table = "dbo.Invoices" }, Engines.SqlServer));
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    private Task AddCredentialAsync(string name, Dictionary<string, string?>? settings, Dictionary<string, string?>? secrets = null, string kind = "database") =>
        AddCredentialAsync(_host, name, settings, secrets, kind);

    private static async Task AddCredentialAsync(TestHost host, string name, Dictionary<string, string?>? settings, Dictionary<string, string?>? secrets = null, string kind = "database")
    {
        await using var scope = host.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput(name, kind, settings ?? [], secrets ?? []), new AuditActor("user-1"), Token);
        Assert.Empty(result.Problems);
    }

    // A dialect that reads every statement as one read, so only the read-only connection stands in the way.
    private sealed class LetEverythingThrough : IQueryDialect
    {
        public string Id => SqliteQueryDialect.DialectId;

        public QueryAnalysis Analyze(string query) => new() { Tokens = [], Statements = [new QueryStatement(QueryStatementKind.Read, "SELECT", 0)] };
    }
}

/// <summary>The <c>invoices.db</c> fixture (iteration 2 §9): a SQLite file created by the test.</summary>
internal static class InvoicesDb
{
    public static byte[] Create() => Create("""
        CREATE TABLE Invoices (id INTEGER PRIMARY KEY, client TEXT NOT NULL, amount NUMERIC, issued DATE, paid BOOLEAN);
        INSERT INTO Invoices VALUES (1, 'Acme', 120.50, '2026-01-05', 1);
        INSERT INTO Invoices VALUES (2, 'Acme', 80, '2026-02-10', 0);
        INSERT INTO Invoices VALUES (3, 'Globex', 200, '2026-03-01', 1);
        INSERT INTO Invoices VALUES (4, 'Initech', NULL, '2026-03-20', 0);
        """);

    /// <summary>A SQLite file made by some statements.</summary>
    public static byte[] Create(string sql)
    {
        var path = Path.Combine(Path.GetTempPath(), "neurail-tests", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
