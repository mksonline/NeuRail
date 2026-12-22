using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tests.Tables;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Ontologies;

/// <summary>
/// The ontology introspectors (spec §5.3): SQLite through a database credential and CSV or Excel files in a store
/// draft things, details and links; the suggested baseline merges sources; and a Data Table read stays inside an
/// ontology at run time (FCH7407).
/// </summary>
public sealed class OntologyIntrospectionTests : IAsyncLifetime
{
    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores));
        _stores.Files["shop.db"] = ShopDb();
        _stores.Files["sales.csv"] = Encoding.UTF8.GetBytes("region,day,amount,won\nNorth,2026-07-01,1200.50,yes\nSouth,2026-08-15,900,no\n");
        await using var scope = _host.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("Shop", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "shop.db" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(result.Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task DraftAsync_SqliteWithAForeignKey_DraftsThingsDetailsAndTheLink()
    {
        var draft = await DraftAsync(new OntologySource(OntologySourceKind.Database, "Shop"));

        Assert.Equal(["Customer", "Invoice"], draft.Classes.Keys);
        var invoice = draft.Classes["Invoice"];
        Assert.Equal(["id", "customer", "amount", "issued"], invoice.Slots);
        Assert.Equal(("Shop", "invoices", OntologyAnnotations.Draft), (invoice.Annotation(OntologyAnnotations.Source), invoice.Annotation(OntologyAnnotations.Table), invoice.Annotation(OntologyAnnotations.Status)));
        var link = draft.SlotOf("Invoice", "customer")!;
        Assert.Equal(("Customer", true, "customer_id", OntologyAnnotations.Draft), (link.Range, link.Required, link.Annotation(OntologyAnnotations.Column), link.Annotation(OntologyAnnotations.Status)));
        Assert.Equal(("integer", true), (draft.Slots["id"].Range, draft.Slots["id"].Identifier));
        Assert.Equal(("decimal", "date"), (draft.Slots["amount"].Range, draft.Slots["issued"].Range));
        Assert.False(draft.IsConfirmed("Invoice"));
    }

    [Fact]
    public async Task DraftAsync_Sqlite_RoundTripsAndValidatesWithoutErrors()
    {
        var draft = await DraftAsync(new OntologySource(OntologySourceKind.Database, "Shop"));

        var yaml = OntologySerializer.Write(draft, OntologyFormat.Yaml);
        var read = OntologySerializer.Read(yaml);
        Assert.Equal(draft, read.Document);
        Assert.DoesNotContain(
            OntologyValidator.Default.Validate(draft, new OntologyValidationContext { Sources = new HashSet<string>(["Shop"]) }),
            issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public async Task DraftAsync_CsvFile_TypesTheColumnsFromTheRows()
    {
        var draft = await DraftAsync(new OntologySource(OntologySourceKind.File, "$store:Data", "sales.csv"));

        var sale = Assert.Single(draft.Classes);
        Assert.Equal(("Sale", "sales.csv", "$store:Data"), (sale.Key, sale.Value.Annotation(OntologyAnnotations.Table), sale.Value.Annotation(OntologyAnnotations.Source)));
        Assert.Equal(["region", "day", "amount", "won"], sale.Value.Slots);
        Assert.Equal(((string?)null, "date", "decimal", "boolean"), (draft.Slots["region"].Range, draft.Slots["day"].Range, draft.Slots["amount"].Range, draft.Slots["won"].Range));
    }

    [Fact]
    public async Task DraftAsync_ExcelFile_DraftsOneThingPerVisibleSheet()
    {
        _stores.Files["book.xlsx"] = await WorkbookAsync(
            new Table("Orders", [new TableColumn("order_no", ColumnType.Number), new TableColumn("placed", ColumnType.Date)], [[1m, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)]]),
            new Table("Regions", [new TableColumn("name", ColumnType.Text)], [["North"]]));

        var draft = await DraftAsync(new OntologySource(OntologySourceKind.File, "$store:Data", "book.xlsx"));

        Assert.Equal(["Order", "Region"], draft.Classes.Keys);
        Assert.Equal("book.xlsx#Orders", draft.Classes["Order"].Annotation(OntologyAnnotations.Table));
        Assert.Equal("decimal", draft.Slots["order_no"].Range);
    }

    [Fact]
    public async Task CanDraft_PicksTheIntrospectorByKindAndExtension()
    {
        await using var scope = _host.CreateScope();
        var introspectors = scope.ServiceProvider.GetServices<IOntologyIntrospector>().ToList();

        Assert.Single(introspectors, each => each.CanDraft(new OntologySource(OntologySourceKind.Database, "Shop")));
        Assert.Single(introspectors, each => each.CanDraft(new OntologySource(OntologySourceKind.File, "$store:Data", "a.xlsx")));
        Assert.DoesNotContain(introspectors, each => each.CanDraft(new OntologySource(OntologySourceKind.File, "$store:Data", "a.pdf")));
    }

    [Fact]
    public async Task RefreshAsync_TwoSources_MergesAndKeepsOtherSourcesOnTheNextRefresh()
    {
        await using var scope = _host.CreateScope();
        var suggestions = scope.ServiceProvider.GetRequiredService<OntologySuggestions>();
        var both = await suggestions.RefreshAsync("Shop", null, [new(OntologySourceKind.Database, "Shop"), new(OntologySourceKind.File, "$store:Data", "sales.csv")], Token);

        var again = await suggestions.RefreshAsync("Shop", both, [new(OntologySourceKind.File, "$store:Data", "sales.csv")], Token);

        Assert.Equal(["Customer", "Invoice", "Sale"], both.Classes.Keys);
        Assert.Equal(["Customer", "Invoice", "Sale"], again.Classes.Keys);
        Assert.Equal(both.Slots.Keys.Order(), again.Slots.Keys.Order());
    }

    [Fact]
    public async Task RefreshAsync_UnknownCredential_SaysWhich()
    {
        await using var scope = _host.CreateScope();

        var exception = await Assert.ThrowsAsync<WidgetException>(() =>
            scope.ServiceProvider.GetRequiredService<OntologySuggestions>().RefreshAsync("X", null, [new(OntologySourceKind.Database, "Nowhere")], Token));

        Assert.Contains("Nowhere", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WholeTableInsideAnOntology_ReadsOnlyTheConfirmedColumns()
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true);

        var table = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Table = "customers", Ontology = "Billing" });

        Assert.Equal(["id", "name"], table.Columns.Select(column => column.Name));
    }

    [Theory]
    [InlineData("SELECT name FROM invoices")]
    [InlineData("SELECT email FROM customers")]
    [InlineData("SELECT * FROM customers")]
    public async Task ReadAsync_QueryOutsideTheOntology_IsRefusedWithFch7407(string sql)
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = sql, Ontology = "Billing" }));

        Assert.StartsWith(IssueCodes.QueryOutsideOntology, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_PersonalColumnUnderAnOntology_IsLabelledAndMaskedAtTheSource()
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true, confirmedEmail: true);

        var table = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Table = "customers", Ontology = "Billing" });

        Assert.Equal([Sensitivity.Internal, Sensitivity.Internal, Sensitivity.Confidential], table.Columns.Select(column => column.Sensitivity));
        var text = (string)BuiltInDataTypes.TableToText.Convert(table);
        Assert.DoesNotContain("ap@acme.test", text, StringComparison.Ordinal);
        Assert.Contains("Acme", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SELECT name, email AS contact FROM customers")]
    [InlineData("SELECT name, upper(email) AS contact FROM customers")]
    public async Task ReadAsync_RenamedOrComputedColumn_WhereTheThingHasAConfidentialDetail_IsMasked(string sql)
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true, confirmedEmail: true);

        var table = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = sql, Ontology = "Billing" });

        Assert.Equal([Sensitivity.Internal, Sensitivity.Confidential], table.Columns.Select(column => column.Sensitivity));
        Assert.DoesNotContain("@acme.test", (string)BuiltInDataTypes.TableToText.Convert(table), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("SELECT email AS name FROM customers", new[] { true })]
    [InlineData("SELECT email name, id FROM customers", new[] { true, false })]
    [InlineData("SELECT name, id FROM customers", new[] { false, false })]
    [InlineData("SELECT n.name FROM (SELECT email AS name FROM customers) AS n", new[] { true })]
    [InlineData("SELECT 'customers'.'email' AS name FROM customers", new[] { true })]
    public async Task ReadAsync_WrittenQuery_LabelsByWhereTheValuesComeFrom(string sql, bool[] confidential)
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true, confirmedEmail: true);

        var table = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = sql, Ontology = "Billing" });

        Assert.Equal(confidential, table.Columns.Select(column => column.Sensitivity == Sensitivity.Confidential));
        Assert.DoesNotContain("@acme.test", (string)BuiltInDataTypes.TableToText.Convert(table), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadAsync_Floor_LabelsEveryColumnWithOrWithoutAnOntology()
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true);

        var floored = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = "SELECT name FROM customers", Ontology = "Billing", Floor = Sensitivity.Confidential });
        var plain = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = "SELECT email FROM customers" });
        var internalFloor = await ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = "SELECT email FROM customers", Floor = Sensitivity.Internal });

        Assert.Equal(Sensitivity.Confidential, Assert.Single(floored.Columns).Sensitivity);
        // With no ontology the email column is tagged by its name (DEC-108); before, it came back unlabelled, and
        // Internal under an Internal floor.
        Assert.Equal(Sensitivity.Confidential, Assert.Single(plain.Columns).Sensitivity);
        Assert.Equal(Sensitivity.Confidential, Assert.Single(internalFloor.Columns).Sensitivity);
    }

    [Fact]
    public async Task ReadAsync_WholeTableThatIsADraft_IsRefused()
    {
        await AddOntologyAsync("Billing", confirmedCustomer: false);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Shop"), Table = "customers", Ontology = "Billing" }));

        Assert.Contains("isn't a confirmed thing", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_OntologyThatDoesNotExist_SaysSo()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("Shop"), Sql = "SELECT name FROM customers", Ontology = "Gone" }));

        Assert.Contains("no ontology named \"Gone\"", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindAsync_ByNameOrReference_ReadsTheDocument()
    {
        await AddOntologyAsync("Billing", confirmedCustomer: true);
        await using var scope = _host.CreateScope();
        var ontologies = scope.ServiceProvider.GetRequiredService<IOntologies>();

        Assert.Equal("Billing", (await ontologies.FindAsync("billing", Token))?.Name);
        Assert.Equal("Billing", (await ontologies.FindAsync("$onto:Billing", Token))?.Name);
        Assert.Null(await ontologies.FindAsync("Gone", Token));
    }

    [Fact]
    public async Task FindAsync_UnreadableDocument_SaysWhereToFixIt()
    {
        await using (var scope = _host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            db.Ontologies.Add(new OntologyRecord { Name = "Broken", Document = "name: [x" });
            await db.SaveChangesAsync(Token);
        }

        await using var read = _host.CreateScope();
        var exception = await Assert.ThrowsAsync<WidgetException>(() => read.ServiceProvider.GetRequiredService<IOntologies>().FindAsync("Broken", Token));

        Assert.Contains("Ontologies page", exception.Recommendation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("customers", "Customer")]
    [InlineData("dbo.order_items", "OrderItem")]
    [InlineData("categories", "Category")]
    [InlineData("addresses", "Address")]
    [InlineData("status", "Status")]
    [InlineData("sales.csv", "Sale")]
    [InlineData("book.xlsx#Sheet 1", "Sheet1")]
    [InlineData("2024_orders", "T2024Order")]
    [InlineData("___", "Thing")]
    public void ClassName_Table_IsPascalCaseAndSingular(string table, string expected) =>
        Assert.Equal(expected, OntologyDraftBuilder.ClassName(table));

    [Theory]
    [InlineData("sqlite", "INTEGER", "integer")]
    [InlineData("sqlite", "VARCHAR(20)", null)]
    [InlineData("sqlite", "NUMERIC(10,2)", "decimal")]
    [InlineData("sqlite", "DOUBLE", "float")]
    [InlineData("sqlite", "DATETIME", "datetime")]
    [InlineData("sqlite", "BOOLEAN", "boolean")]
    [InlineData("sqlite", "BLOB", null)]
    [InlineData("sqlserver", "bigint", "integer")]
    [InlineData("sqlserver", "money", "decimal")]
    [InlineData("sqlserver", "datetime2", "datetime")]
    [InlineData("sqlserver", "date", "date")]
    [InlineData("sqlserver", "bit", "boolean")]
    [InlineData("sqlserver", "real", "float")]
    [InlineData("sqlserver", "nvarchar", null)]
    public void Range_DeclaredType_IsTheLinkMLType(string engine, string declared, string? expected) =>
        Assert.Equal(expected, Engines.All.Find(engine)!.RangeOf(declared));

    [Fact]
    public void Add_SameColumnNameWithAnotherDefinition_IsNamedAfterItsThing()
    {
        var builder = new OntologyDraftBuilder();

        builder.Add(
            "Db",
            [
                new DraftTable("customers", [new DraftColumn("code", "integer", Identifier: true)]),
                new DraftTable("orders", [new DraftColumn("code"), new DraftColumn("Order Date", "date")]),
            ],
            []);
        var draft = builder.Build("Db");

        Assert.Equal(["code"], draft.Classes["Customer"].Slots);
        Assert.Equal(["order_code", "Order_Date"], draft.Classes["Order"].Slots);
        Assert.Equal("Order Date", draft.Slots["Order_Date"].Annotation(OntologyAnnotations.Column));
    }

    [Fact]
    public void Read_SqlServerRows_KeepTheSchemaAndOneColumnKeys()
    {
        var columns = new Table("Schema", [new("table_name", ColumnType.Text), new("column_name", ColumnType.Text), new("column_type", ColumnType.Text), new("pk", ColumnType.Number), new("not_null", ColumnType.Number)],
        [
            ["dbo.orders", "order_id", "int", 1m, 1m],
            ["dbo.orders", "customer_id", "int", 0m, 1m],
            ["dbo.lines", "order_id", "int", 1m, 1m],
            ["dbo.lines", "line_no", "int", 1m, 1m],
        ]);
        var keys = new Table("Schema", [new("table_name", ColumnType.Text), new("column_name", ColumnType.Text), new("target_table", ColumnType.Text)], [["dbo.lines", "order_id", "dbo.orders"]]);

        var (tables, links) = DatabaseOntologyIntrospector.Read(Engines.SqlServer, columns, keys);

        Assert.Equal(["dbo.orders", "dbo.lines"], tables.Select(table => table.Table));
        Assert.True(tables[0].Columns[0].Identifier);
        Assert.DoesNotContain(tables[1].Columns, column => column.Identifier);
        Assert.Equal(new DraftLink("dbo.lines", "order_id", "dbo.orders"), Assert.Single(links));
    }

    private async Task<OntologyDocument> DraftAsync(OntologySource source)
    {
        await using var scope = _host.CreateScope();
        var introspector = scope.ServiceProvider.GetServices<IOntologyIntrospector>().Single(each => each.CanDraft(source));
        return await introspector.DraftAsync(source, Token);
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }

    // The drafted Shop ontology, with Customer confirmed or not; its email stays a draft detail.
    private async Task AddOntologyAsync(string name, bool confirmedCustomer, bool confirmedEmail = false)
    {
        var draft = await DraftAsync(new OntologySource(OntologySourceKind.Database, "Shop"));
        var customer = draft.Classes["Customer"];
        if (confirmedCustomer && confirmedEmail)
        {
            customer = customer.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed);
        }
        else if (confirmedCustomer)
        {
            customer = customer.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed) with
            {
                SlotUsage = OntologyMap.Of(("email", new OntologySlot { Annotations = OntologyMap.Of((OntologyAnnotations.Status, OntologyValue.Of(OntologyAnnotations.Draft))) })),
            };
        }

        var document = draft with { Name = name, Classes = draft.Classes.SetItem("Customer", customer) };
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Ontologies.Add(new OntologyRecord { Name = name, Document = OntologySerializer.Write(document, OntologyFormat.Yaml) });
        await db.SaveChangesAsync(Token);
    }

    private static async Task<byte[]> WorkbookAsync(params Table[] tables)
    {
        using var output = new MemoryStream();
        await new NeuRail.Infrastructure.Spreadsheets.OpenXmlSpreadsheetWriter().WriteXlsxAsync(tables, output, Token);
        return output.ToArray();
    }

    private static byte[] ShopDb()
    {
        var path = Path.Combine(Path.GetTempPath(), "neurail-tests", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, email TEXT);
                    CREATE TABLE invoices (id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL REFERENCES customers(id), amount NUMERIC, issued DATE);
                    INSERT INTO customers VALUES (1, 'Acme', 'ap@acme.test');
                    INSERT INTO invoices VALUES (1, 1, 120.50, '2026-01-05');
                    """;
                command.ExecuteNonQuery();
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>One store's files as bytes.</summary>
    private sealed class ByteStores : IDocumentStores
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StoreItem>>([.. Files.Keys.Select(path => new StoreItem(path, false, null))]);

        public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken) =>
            Files.TryGetValue(path, out var bytes)
                ? Task.FromResult<Stream>(new MemoryStream(bytes, writable: false))
                : throw new WidgetException($"The store has no file \"{path}\".");

        public Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("MgrID", "mgr")]
    [InlineData("mgr_id", "mgr")]
    [InlineData("MGR_ID", "mgr")]
    [InlineData("ManagerId", "manager")]
    [InlineData("reports_to", "reports_to")]
    [InlineData("paid", "paid")]
    [InlineData("ParentKey", "parent_key")]
    [InlineData("_id", "employee")]
    public void Draft_ForeignKeyToItsOwnTable_IsNamedAfterItsColumn(string column, string expected)
    {
        var builder = new OntologyDraftBuilder();
        builder.Add("Db", [new DraftTable("Employees", [new DraftColumn("EmpNo", "integer", Identifier: true), new DraftColumn(column, "integer")])], [new DraftLink("Employees", column, "Employees")]);

        var draft = builder.Build("Db");

        Assert.Equal(["EmpNo", expected], draft.Classes["Employee"].Slots);
        Assert.Equal("Employee", draft.Slots[expected].Range);
        Assert.Equal(column, draft.Slots[expected].Annotation(OntologyAnnotations.Column));
    }

    [Fact]
    public void Draft_OtherForeignKeys_KeepTheirNames()
    {
        var builder = new OntologyDraftBuilder();
        builder.Add(
            "Db",
            [
                new DraftTable("customers", [new DraftColumn("id", "integer", Identifier: true)]),
                new DraftTable("orders", [new DraftColumn("customer_id"), new DraftColumn("CustNo")]),
            ],
            [new DraftLink("orders", "customer_id", "customers"), new DraftLink("orders", "CustNo", "customers")]);

        Assert.Equal(["customer", "order_customer"], builder.Build("Db").Classes["Order"].Slots);
    }
}
