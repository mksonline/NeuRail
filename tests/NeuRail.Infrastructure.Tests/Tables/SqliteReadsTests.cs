using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The ontology's second wall on SQLite (DEC-131): what SQLite itself says a command reads, whatever QueryGuard let
/// through. The invoices ontology confirms customers (id, name, email) and invoices (id, customer_id, amount, issued).
/// </summary>
public sealed class SqliteReadsTests
{
    private const string Schema = """
        CREATE TABLE customers (id INTEGER PRIMARY KEY, name, email, phone, "true", "É", initial AS (substr(phone, 1, 1)));
        CREATE TABLE invoices (id INTEGER PRIMARY KEY, customer_id, amount, issued, phone);
        CREATE TABLE payments (id, name);
        CREATE TABLE "é" (id);
        CREATE INDEX ix ON customers (phone);
        INSERT INTO customers (name, email, phone) VALUES ('Ana', 'ana@example.com', 'secret');
        """;

    // The ontology's two tables as views, one with a CTE of its own, over tables nobody confirmed.
    private const string Views = """
        CREATE TABLE people (id INTEGER PRIMARY KEY, name, email, phone);
        CREATE TABLE bills (id, person, amount, issued);
        CREATE VIEW customers AS SELECT id, name, email, phone, substr(phone, 1, 1) AS initial FROM people;
        CREATE VIEW invoices AS WITH b AS (SELECT * FROM bills) SELECT b.id, person AS customer_id, amount, issued, 1 AS phone FROM b;
        INSERT INTO people (name, phone) VALUES ('Ana', 'secret');
        """;

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("SELECT phone FROM customers", "customers.phone")]
    [InlineData("SELECT name FROM customers WHERE phone = 'x'", "customers.phone")]
    [InlineData("SELECT name FROM customers ORDER BY phone", "customers.phone")]
    [InlineData("SELECT true FROM customers", "customers.true")]
    [InlineData("SELECT \"É\" FROM customers", "customers.É")]
    [InlineData("SELECT initial FROM customers", "customers.initial")]
    [InlineData("SELECT * FROM customers", "customers.phone")]
    [InlineData("SELECT c.name FROM customers c JOIN invoices i USING (phone)", "USING")]
    [InlineData("SELECT c.name FROM customers c NATURAL JOIN invoices i", "NATURAL")]
    [InlineData("SELECT c.name FROM customers c LEFT NATURAL JOIN invoices i", "NATURAL")]
    [InlineData("WITH customers AS (SELECT phone AS name FROM main.customers) SELECT name FROM customers", "customers.phone")]
    [InlineData("SELECT d.name FROM (SELECT phone AS name FROM customers) AS d", "customers.phone")]
    [InlineData("SELECT name FROM payments", "payments.name")]
    [InlineData("SELECT count(*) FROM payments", "payments")]
    [InlineData("WITH payments AS (SELECT 1 AS x) SELECT count(*) FROM main.payments", "payments")]
    [InlineData("SELECT 1 WHERE 1 IN (SELECT id FROM payments)", "payments.id")]
    // Rows read by an index come in its order, which tells of a column nobody confirmed.
    [InlineData("SELECT name FROM customers INDEXED BY ix", "INDEXED BY")]
    [InlineData("SELECT name FROM customers AS c INDEXED BY 'ix'", "INDEXED BY")]
    [InlineData("SELECT (WITH payments AS (SELECT 1 AS x) SELECT x FROM payments) AS a, (SELECT count(*) FROM payments) AS b", "payments")]
    [InlineData("WITH \"É\" AS (SELECT 1 AS x) SELECT count(*) FROM \"é\"", "é")]
    [InlineData("SELECT count(*) FROM payments WINDOW a AS (), payments AS ()", "payments")]
    [InlineData("SELECT c.name AS \u00A0 FROM customers c JOIN invoices i USING (phone)", "a query NeuRail can't read")]
    [InlineData("SELECT c.name -- \r FROM customers c JOIN invoices i USING (phone)\nFROM customers c", "a query NeuRail can't read")]
    [InlineData("SELECT sql FROM sqlite_schema", "sqlite_master.sql")]
    [InlineData("SELECT name FROM pragma_table_info('customers')", "pragma_table_info.name")]
    [InlineData("SELECT count(*) FROM pragma_table_info('customers')", "pragma_table_info")]
    [InlineData("SELECT value FROM json_each('[1]')", "json_each.value")]
    public void FirstUnconfirmed_ReadsMoreThanTheOntologyConfirms_NamesIt(string query, string expected) =>
        Assert.Equal(expected, FirstUnconfirmed(Schema, query));

    [Theory]
    [InlineData("SELECT name, email FROM customers WHERE id > 0 ORDER BY name LIMIT 5")]
    [InlineData("SELECT NAME FROM Customers")]
    [InlineData("SELECT count(*) FROM customers")]
    [InlineData("SELECT c.name, sum(i.amount) FROM customers c JOIN invoices i ON i.customer_id = c.id GROUP BY c.name")]
    [InlineData("WITH t AS (SELECT name AS n FROM customers) SELECT n FROM t")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT count(*) FROM t")]
    [InlineData("WITH payments AS (SELECT 1 AS x) SELECT count(*) FROM payments")]
    [InlineData("WITH RECURSIVE r(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM r WHERE x < 3) SELECT x FROM r")]
    [InlineData("SELECT name FROM customers WHERE id IN (SELECT customer_id FROM invoices)")]
    [InlineData("SELECT natural.name FROM customers AS natural JOIN invoices AS i ON i.customer_id = natural.id")]
    [InlineData("SELECT @p1 AS value")]
    public void FirstUnconfirmed_OnlyConfirmedReads_IsNull(string query) => Assert.Null(FirstUnconfirmed(Schema, query));

    [Theory]
    [InlineData("SELECT name FROM customers")]
    [InlineData("SELECT count(*) FROM customers")]
    [InlineData("SELECT count(*) FROM invoices")]
    [InlineData("SELECT amount FROM Invoices AS i")]
    [InlineData("SELECT c.name, i.amount FROM customers c JOIN invoices i ON i.customer_id = c.id")]
    [InlineData("WITH t AS (SELECT name FROM customers) SELECT name FROM t")]
    public void FirstUnconfirmed_ConfirmedView_ReadsWhatItIsMadeOf(string query) => Assert.Null(FirstUnconfirmed(Views, query));

    [Theory]
    [InlineData("SELECT phone FROM customers", "customers.phone")]
    [InlineData("SELECT initial FROM customers", "customers.initial")]
    [InlineData("SELECT phone FROM people", "people.phone")]
    [InlineData("SELECT count(*) FROM people", "people")]
    [InlineData("SELECT count(*) FROM main.people", "people")]
    [InlineData("SELECT people.name FROM customers JOIN people ON 1", "people.name")]
    // A CTE named as the view, or as the CTE inside one, reads as the view does in SQLite's report.
    [InlineData("WITH customers AS (SELECT phone AS p FROM people) SELECT p FROM customers", "people.phone")]
    [InlineData("WITH CUSTOMERS(p) AS (SELECT phone FROM people) SELECT p FROM CUSTOMERS", "people.phone")]
    [InlineData("WITH 'customers' AS MATERIALIZED (SELECT phone AS p FROM people) SELECT p FROM customers", "people.phone")]
    [InlineData("WITH b AS (SELECT amount AS a FROM bills) SELECT a FROM b", "bills.amount")]
    public void FirstUnconfirmed_WhatAViewHides_NamesIt(string query, string expected) => Assert.Equal(expected, FirstUnconfirmed(Views, query));

    [Fact]
    public void FirstUnconfirmed_FullTextTable_RunsAndHidesItsOtherColumns()
    {
        const string schema = "CREATE VIRTUAL TABLE customers USING fts5(name, phone); INSERT INTO customers VALUES ('Ana Lee', 'secret'); CREATE TABLE invoices (id);";
        using var connection = Open(schema);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM customers WHERE name MATCH 'lee'";

        Assert.Null(SqliteReads.FirstUnconfirmed(command, Rule(), Token));
        Assert.Equal("Ana Lee", command.ExecuteScalar());
        Assert.Equal("customers.phone", FirstUnconfirmed(schema, "SELECT phone FROM customers"));
        Assert.Equal("customers_content.c1", FirstUnconfirmed(schema, "SELECT c1 FROM customers_content"));
    }

    [Theory]
    [InlineData("fts5", "SELECT name FROM customers('secret')", "customers")]
    [InlineData("fts5", "SELECT name FROM customers WHERE customers MATCH 'secret'", "customers.customers")]
    // In FTS3 and FTS4 the text searched for can name another column.
    [InlineData("fts4", "SELECT name FROM customers WHERE name MATCH 'phone:secret'", "MATCH")]
    [InlineData("fts3", "SELECT name FROM customers WHERE match(@p1, name)", "MATCH")]
    public void FirstUnconfirmed_FullTextSearchOfAnotherColumn_NamesIt(string module, string query, string expected) =>
        Assert.Equal(expected, FirstUnconfirmed($"CREATE VIRTUAL TABLE customers USING {module}(name, phone); CREATE TABLE invoices (id);", query));

    [Theory]
    [InlineData("SELECT \"\" FROM customers")]
    [InlineData("SELECT name FROM customers WHERE 'm' < \"\"")]
    [InlineData("SELECT * FROM customers")]
    public void FirstUnconfirmed_ColumnWithAnEmptyName_IsRefused(string query) =>
        Assert.Equal("customers", FirstUnconfirmed("CREATE TABLE customers (id, name, email, \"\"); CREATE TABLE invoices (id);", query));

    [Fact]
    public void FirstUnconfirmed_FullTextSearchThroughAView_IsRefused() =>
        Assert.Equal("MATCH", FirstUnconfirmed(
            "CREATE VIRTUAL TABLE docs USING fts4(name, phone); CREATE VIEW customers AS SELECT name FROM docs; CREATE TABLE invoices (id);",
            "SELECT name FROM customers WHERE match('phone:4*', name)"));

    [Fact]
    public async Task FirstUnconfirmed_ManyTablesAndViews_StaysQuick()
    {
        using var connection = Open("CREATE TABLE people (name)");
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA writable_schema = 1; WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 50000) "
            + "INSERT INTO sqlite_schema (type, name, tbl_name, rootpage, sql) SELECT 'view', 'v' || i, 'v' || i, 0, 'CREATE VIEW v' || i || ' AS SELECT 1 AS a' FROM n; PRAGMA writable_schema = RESET;";
        command.ExecuteNonQuery();
        command.CommandText = "SELECT 1 AS a";

        var refused = await Task.Run(() => SqliteReads.FirstUnconfirmed(command, Rule(), Token), Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Null(refused);
    }

    [Fact]
    public void FirstUnconfirmed_FullTextTableWithNothingToHide_MaySearch() =>
        Assert.Null(FirstUnconfirmed("CREATE VIRTUAL TABLE customers USING fts4(name, email)", "SELECT name FROM customers WHERE name MATCH 'email:ana'"));

    [Theory]
    [InlineData("DELETE FROM customers")]
    [InlineData("PRAGMA table_info(customers)")]
    [InlineData("ATTACH ':memory:' AS other")]
    public void FirstUnconfirmed_NotARead_IsRefused(string query) => Assert.NotNull(FirstUnconfirmed(Schema, query));

    [Fact]
    public void FirstUnconfirmed_TablesWhoseNamesDifferInCaseOnly_AreRefused()
    {
        const string schema = "CREATE TABLE \"é\" (name); CREATE TABLE \"É\" (name);";
        var ontology = Invoices with
        {
            Classes = Invoices.Classes.SetItem("Customer", Invoices.Classes["Customer"].WithAnnotation(OntologyAnnotations.Table, "É")),
        };
        using var connection = Open(schema);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM \"é\"";

        Assert.Equal("é.name", SqliteReads.FirstUnconfirmed(command, new OntologyQueryRule(ontology, "invoices"), Token));
    }

    [Fact]
    public void FirstUnconfirmed_BadQuery_LeavesSQLiteItsOwnError() =>
        Assert.Contains("no such column", Assert.Throws<SqliteException>(() => FirstUnconfirmed(Schema, "SELECT nope FROM customers")).Message, StringComparison.Ordinal);

    [Fact]
    public void FirstUnconfirmed_Afterwards_TheConnectionReadsAsBefore()
    {
        using var connection = Open(Schema);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT phone FROM customers";
        Assert.NotNull(SqliteReads.FirstUnconfirmed(command, Rule(), Token));

        Assert.Equal("secret", command.ExecuteScalar());
    }

    [Fact]
    public async Task ReadAsync_QueryTheGuardMissed_IsStoppedBySQLite()
    {
        var stores = new ByteStores();
        await using var host = await TestHost.StartAsync(services => services
            .AddScoped<IDocumentStores>(_ => stores)
            .RemoveAll<IQueryDialect>()
            .AddSingleton<IQueryDialect>(new LetsEverythingThrough()));
        stores.Files["invoices.db"] = HrFiles.Db(Schema);
        await HrFiles.SaveAsync(host, "books", Invoices, Token);
        await using var scope = host.CreateScope();
        var created = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("invoices", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(created.Problems);
        var source = scope.ServiceProvider.GetRequiredService<IDataTableSource>();
        Task<Table> Read(string sql) => source.ReadAsync(new DataTableQuery { Connection = new("invoices"), Ontology = "books", Sql = sql }, Token);

        var named = await Assert.ThrowsAsync<WidgetException>(() => Read("SELECT phone FROM customers"));
        var hidden = await Assert.ThrowsAsync<WidgetException>(() => Read("SELECT * FROM customers"));
        var table = await Read("SELECT name FROM customers WHERE id = 1");

        Assert.StartsWith($"{IssueCodes.QueryOutsideOntology}: SQLite would read customers.phone", named.Message, StringComparison.Ordinal);
        // A name the query didn't write isn't given away.
        Assert.Contains("would read a table or column", hidden.Message, StringComparison.Ordinal);
        Assert.Equal("Ana", table.Rows[0][0]);
    }

    private static OntologyQueryRule Rule() => new(Invoices, "invoices");

    private static string? FirstUnconfirmed(string schema, string query)
    {
        using var connection = Open(schema);
        using var command = connection.CreateCommand();
        command.CommandText = query;
        return SqliteReads.FirstUnconfirmed(command, Rule(), Token);
    }

    private static SqliteConnection Open(string schema)
    {
        var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = schema;
        create.ExecuteNonQuery();
        return connection;
    }

    // QueryGuard with a hole as large as they come: every query is one read that names nothing.
    private sealed class LetsEverythingThrough : IQueryDialect
    {
        public string Id => SqliteQueryDialect.DialectId;

        public QueryAnalysis Analyze(string query) => new() { Tokens = [], Statements = [new QueryStatement(QueryStatementKind.Read, "SELECT", 0)] };
    }
}
