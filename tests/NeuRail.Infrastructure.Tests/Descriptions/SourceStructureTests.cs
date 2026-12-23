using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Tables.Engines;
using NeuRail.Infrastructure.Tests.Tables;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>What one source object is, and when it counts as changed (R6.1, R6.3).</summary>
public sealed class SourceStructureTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Fingerprint_TheSameStructureOnTwoEngines_IsTheSame()
    {
        var lite = Of(Engines.Sqlite, "pay", ("id", "INTEGER", 1, 1), ("amount", "NUMERIC", 0, 0), ("note", "TEXT", 0, 0));
        var server = Of(Engines.SqlServer, "dbo.pay", ("id", "int", 1, 1), ("amount", "decimal", 0, 0), ("note", "nvarchar", 0, 0));

        Assert.Equal(lite.Columns, server.Columns);
        Assert.Equal(lite.Fingerprint, server.Fingerprint);
    }

    [Theory]
    [InlineData("total", "NUMERIC", 0, 0)]
    [InlineData("amount", "TEXT", 0, 0)]
    [InlineData("amount", "NUMERIC", 1, 0)]
    [InlineData("amount", "NUMERIC", 0, 1)]
    public void Fingerprint_AnyChangeInADatabase_IsAnother(string name, string type, int key, int required) =>
        Assert.NotEqual(Of(Engines.Sqlite, "pay", ("amount", "NUMERIC", 0, 0)).Fingerprint, Of(Engines.Sqlite, "pay", (name, type, key, required)).Fingerprint);

    [Fact]
    public void Fingerprint_AFileWhoseRowsReadAsAnotherType_IsTheSame()
    {
        SourceStructure File(ColumnType type, string name = "a") => SourceStructure.OfRows("$store:Data", "x.csv", new Table("x", [new(name, type)], []));

        Assert.Equal(File(ColumnType.Number).Fingerprint, File(ColumnType.Text).Fingerprint);
        Assert.NotEqual(File(ColumnType.Number).Fingerprint, File(ColumnType.Number, "b").Fingerprint);
    }

    [Theory]
    [InlineData("pay", "hr.pay,sales.pay")]
    [InlineData("hr.pay", "hr.pay")]
    [InlineData("[SALES].[Pay]", "sales.pay")]
    [InlineData("db.hr.pay", "hr.pay")]
    [InlineData("other.pay", "")]
    [InlineData("main.staff", "staff")]
    [InlineData("nothing", "")]
    public void Named_ATableAsPeopleWriteIt_FindsWhatItCanMean(string wanted, string found) =>
        Assert.Equal(found, string.Join(',', SourceStructure.Named(wanted, ["hr.pay", "sales.pay", "staff"], name => name)));

    [Fact]
    public void Object_TwoSchemas_AreTwoObjectsWithOneKey()
    {
        var (hr, sales) = (new SourceStructure("db", "hr.pay", [], false), new SourceStructure("db", "sales.pay", [], false));

        Assert.Equal(hr.Key, sales.Key);
        Assert.NotEqual(hr.Object, sales.Object);
    }

    [Fact]
    public async Task SaveAsync_OverTheCap_TheLeastRecentlyUsedGoes()
    {
        await using var host = await TestHost.StartAsync();
        var store = host.Services.GetRequiredService<SourceDescriptionStore>();
        await using (var scope = host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            db.SourceDescriptions.AddRange(Enumerable.Range(0, SourceDescription.MaxPerWorkspace).Select(i => new SourceDescription
            {
                Id = Guid.NewGuid(),
                Source = "DB",
                Table = $"T{i}",
                Object = $"t{i}",
                SourceName = "db",
                Name = $"t{i}",
                Columns = "[]",
                ValueTags = "[]",
                Fingerprint = "x",
                UsedAt = host.Time.GetUtcNow().UtcDateTime.AddDays(i == 7 ? -30 : -2),
            }));
            await db.SaveChangesAsync(Token);
        }

        // Finding one counts as using it.
        Assert.Single(await store.FindAsync(host.WorkspaceId, "DB", ["T8"], Token));
        await store.SaveAsync(host.WorkspaceId, new SourceStructure("db", "new", [], false), FoundTags.None, isFresh: true, Token);

        Assert.Empty(await store.FindAsync(host.WorkspaceId, "DB", ["T7"], Token));
        Assert.Equal(host.Time.GetUtcNow().UtcDateTime, Assert.Single(await store.FindAsync(host.WorkspaceId, "DB", ["T8"], Token)).UsedAt);
        Assert.Single(await store.FindAsync(host.WorkspaceId, "DB", ["NEW"], Token));
    }

    [Fact]
    public async Task SaveAsync_TwoSchemas_KeepsTwoThatLabelsFindByOneKey()
    {
        await using var host = await TestHost.StartAsync();
        var store = host.Services.GetRequiredService<SourceDescriptionStore>();
        await store.SaveAsync(host.WorkspaceId, new SourceStructure("db", "hr.pay", [new("a")], false), new FoundTags(["a"], ValuesSeen: true), isFresh: true, Token);
        await store.SaveAsync(host.WorkspaceId, new SourceStructure("db", "sales.pay", [new("b")], false), FoundTags.None, isFresh: true, Token);

        var found = await store.FindAsync(host.WorkspaceId, "DB", ["PAY"], Token);

        Assert.Equal(["hr.pay: a", "sales.pay: "], found.Select(row => $"{row.Name}: {string.Join(',', SourceDescriptionStore.TagsOf(row))}"));
    }

    [Fact]
    public void Document_ADetailNamedAfterItsThing_StillSaysItsColumn()
    {
        var document = SourceStructure.Document([new("db", "People", [new("Email", Required: true)], false), new("db", "Teams", [new("Email")], false)]);

        Assert.Equal("Email", document.Slots["team_Email"].Annotation(OntologyAnnotations.Column));
    }

    [Theory]
    [InlineData("SELECT * FROM (SELECT id FROM a WHERE id = 1) q, b", "a,b")]
    [InlineData("SELECT COUNT(x), y FROM a", "a")]
    public void QueryTables_NestedQueries_FindsEveryTable(string sql, string names) =>
        Assert.Equal(names, string.Join(',', QueryTables.Of(new SqliteQueryDialect().Analyze(sql).Tokens)));

    [Fact]
    public void Document_OneObject_IsOneThingWithItsKey()
    {
        var document = SourceStructure.Document([new("hr-db", "Employees", [new("EmpID", "integer", Key: true), new("MgrID", "integer", Target: "Employees")], false)]);

        Assert.Equal(["Employee"], document.Classes.Keys);
        Assert.True(document.Slots["EmpID"].Identifier);
        Assert.Equal("Employee", document.Slots["mgr"].Range);
    }

    private static SourceStructure Of(DatabaseEngine engine, string table, params (string Name, string Type, int Key, int Required)[] columns) =>
        Assert.Single(SourceStructure.OfDatabase(
            "db",
            engine,
            new Table(
                "Schema",
                [.. new[] { "table_name", "column_name", "column_type", "pk", "not_null" }.Select(name => new TableColumn(name, ColumnType.Text))],
                [.. columns.Select(column => (IReadOnlyList<object?>)[table, column.Name, column.Type, column.Key == 1 ? "1" : "0", column.Required == 1 ? "1" : "0"])]),
            new Table("Schema", [], [])));
}
