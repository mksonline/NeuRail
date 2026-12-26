using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Tables;
using NeuRail.TestKit.Ontology;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// Reads of a table that several things share (R5.4 to R5.6, DEC-124): one thing's own columns, the distinct values of a
/// thing made from a column, and a table joined to itself only on a confirmed link.
/// </summary>
public sealed class DataTableThingTests : IAsyncLifetime
{
    private const string SelfJoin = "SELECT e.FirstName, m.FirstName AS Boss FROM Employees e JOIN Employees m ON e.MgrID = m.EmpID";

    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores));
        // One more row with no designation and one with a blank one: neither is a designation.
        const string blanks = "INSERT INTO Employees VALUES (201, 'No', 'Title', NULL, 1, 101), (202, 'Blank', 'Title', '  ', 1, 101);";
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql() + blanks);
        _stores.Files["people.csv"] = Encoding.UTF8.GetBytes(HrSample.Csv() + "201,No,Title,,1,101\n");
        await using var scope = _host.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("hr-db", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(result.Problems);
        await HrFiles.SaveAsync(_host, "hr", HrFiles.Ontology, Token);
        await HrFiles.SaveAsync(_host, "files", HrFiles.On("$store:Data", "people.csv"), Token);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task ReadAsync_ForARowThing_ReadsItsConfirmedColumnsOnly()
    {
        await SaveAsync("drafty", HrFiles.Ontology.With("salary", slot => slot.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)));

        var table = await ReadAsync(Db("drafty", "Employee"));
        var file = await ReadAsync(File("files", "Employee"));

        Assert.Equal(["EmpID", "FirstName", "LastName", "Designation", "MgrID"], table.Columns.Select(column => column.Name));
        Assert.Equal(14, table.Rows.Count);
        Assert.Equal(["EmpID", "FirstName", "LastName", "Designation", "Salary", "MgrID"], file.Columns.Select(column => column.Name));
    }

    [Fact]
    public async Task ReadAsync_ForAThingMadeFromAColumn_ReadsItsDistinctValues()
    {
        var table = await ReadAsync(Db("hr", "Designation"));
        var file = await ReadAsync(File("files", "Designation"));

        foreach (var each in new[] { table, file })
        {
            Assert.Equal("Designation", Assert.Single(each.Columns).Name);
            Assert.Equal(["Analyst", "Director", "Engineer", "Manager"], each.Rows.Select(row => (string)row[0]!).Order(StringComparer.Ordinal));
            Assert.False(each.Truncated);
        }
    }

    [Fact]
    public async Task ReadAsync_DistinctValuesOfAFile_AreLookedForPastTheRowCap()
    {
        // The first two rows hold two of the four values; the cap is on values, not on the rows looked at.
        var some = await ReadAsync(File("files", "Designation") with { MaxRows = 3 });
        var all = await ReadAsync(File("files", "Designation") with { MaxRows = 4 });

        Assert.Equal((3, true, "3 of 4 rows"), (some.Rows.Count, some.Truncated, some.Cut));
        Assert.Equal((4, false), (all.Rows.Count, all.Truncated));
    }

    [Fact]
    public async Task ReadAsync_DistinctNumbers_KeepZero()
    {
        _stores.Files["hr.db"] = HrFiles.Db("CREATE TABLE Employees (Designation INTEGER); INSERT INTO Employees VALUES (0), (0), (2), (NULL);");

        var table = await ReadAsync(Db("hr", "Designation"));

        Assert.Equal([0m, 2m], table.Rows.Select(row => row[0]));
    }

    [Fact]
    public async Task ReadAsync_ThingWithSqlOrWithoutAnOntology_IsRefused()
    {
        var sql = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT EmpID FROM Employees", Ontology = "hr", Thing = "Employee" }));
        var none = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Db("hr", "Employee") with { Ontology = null }));

        Assert.Contains("needs an ontology", sql.Message, StringComparison.Ordinal);
        Assert.Contains("needs an ontology", none.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Nobody")]
    [InlineData("Designation")]
    [InlineData("Elsewhere")]
    public async Task ReadAsync_UnknownOrDraftThing_IsRefused(string thing)
    {
        // Designation is a draft on the same table as the confirmed Employee; Elsewhere lives in another source.
        static OntologyDocument Change(OntologyDocument document) => document with
        {
            Classes = document.Classes
                .SetItem("Designation", document.Classes["Designation"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft))
                .SetItem("Elsewhere", document.Classes["Employee"].WithAnnotation(OntologyAnnotations.Source, "other")),
        };
        await SaveAsync("part", Change(HrFiles.Ontology));
        await SaveAsync("partfile", Change(HrFiles.On("$store:Data", "people.csv")));

        var table = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Db("part", thing)));
        var file = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(File("partfile", thing)));

        Assert.StartsWith($"{thing} on Employees isn't a confirmed thing", table.Message, StringComparison.Ordinal);
        Assert.StartsWith($"{thing} on people.csv isn't a confirmed thing", file.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WholeTableWithTwoThings_ReadsTheirColumnsTogether()
    {
        // Employee's own link to Designation is a draft here, so the column comes from the second thing.
        await SaveAsync("two", HrFiles.Ontology.With("designation", slot => slot.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)));

        var table = await ReadAsync(Db("two", null));

        Assert.Equal(["EmpID", "FirstName", "LastName", "Salary", "MgrID", "Designation"], table.Columns.Select(column => column.Name));
    }

    [Fact]
    public async Task ReadAsync_ColumnReadByTwoThings_TakesTheStricterLabel()
    {
        await SaveAsync("strict", HrFiles.Ontology
            .With("designation_name", slot => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "public"))
            .With("designation", slot => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential")));

        var values = await ReadAsync(Db("strict", "Designation"));
        var query = await ReadAsync(new DataTableQuery { Connection = new("hr-db"), Sql = "SELECT Designation FROM Employees", Ontology = "strict" });

        Assert.Equal(Sensitivity.Confidential, Assert.Single(values.Columns).Sensitivity);
        Assert.Equal(Sensitivity.Confidential, Assert.Single(query.Columns).Sensitivity);
    }

    [Fact]
    public async Task ReadAsync_SelfJoinQuery_NeedsTheConfirmedLink()
    {
        await SaveAsync("nolink", HrFiles.Ontology.With("manager", slot => slot.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)));

        var joined = await ReadAsync(new DataTableQuery { Connection = new("hr-db"), Sql = SelfJoin, Ontology = "hr" });
        // Nothing else is wrong with this one: it joins on two confirmed details.
        var refused = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery
        {
            Connection = new("hr-db"),
            Sql = "SELECT e.FirstName FROM Employees e JOIN Employees m ON e.LastName = m.LastName",
            Ontology = "nolink",
        }));

        Assert.Equal(3, joined.Rows.Count(row => (string?)row[1] == "Priya"));
        Assert.StartsWith(IssueCodes.QueryUnconfirmedLink, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_ValuesOfInAnotherCase_FindsTheColumn()
    {
        var document = HrFiles.Ontology with { Classes = HrFiles.Ontology.Classes.SetItem("Designation", HrFiles.Ontology.Classes["Designation"].WithAnnotation(OntologyAnnotations.ValuesOf, "DESIGNATION")) };
        await SaveAsync("cased", document);

        Assert.Equal(4, (await ReadAsync(Db("cased", "Designation"))).Rows.Count);
    }

    [Fact]
    public void Statement_ForAThingMadeFromAColumn_QuotesItsNames()
    {
        var rule = new OntologyQueryRule(HrFiles.Ontology, "hr-db");
        var query = new DataTableQuery { Table = "Employees", Ontology = "hr", Thing = "Designation" };

        Assert.Equal("SELECT DISTINCT \"Designation\" FROM \"Employees\" WHERE \"Designation\" IS NOT NULL", DataTableSource.Statement(query, Engines.Sqlite, rule));
        Assert.Equal("SELECT DISTINCT [Designation] FROM [Employees] WHERE [Designation] IS NOT NULL", DataTableSource.Statement(query, Engines.SqlServer, rule));
        var hostile = new OntologyQueryRule(HrFiles.Ontology with
        {
            Classes = HrFiles.Ontology.Classes.SetItem("Designation", HrFiles.Ontology.Classes["Designation"].WithAnnotation(OntologyAnnotations.ValuesOf, "a\" FROM x --")),
            Slots = HrFiles.Ontology.Slots.SetItem("designation_name", HrFiles.Ontology.Slots["designation_name"].WithAnnotation(OntologyAnnotations.Column, "a\" FROM x --")),
        }, "hr-db");
        Assert.Throws<WidgetException>(() => DataTableSource.Statement(query, Engines.Sqlite, hostile));
    }

    private static DataTableQuery Db(string ontology, string? thing) => new() { Connection = new("hr-db"), Table = "Employees", Ontology = ontology, Thing = thing };

    private static DataTableQuery File(string ontology, string? thing) => new() { Store = "Data", Path = "people.csv", Ontology = ontology, Thing = thing };

    private Task SaveAsync(string name, OntologyDocument document) => HrFiles.SaveAsync(_host, name, document, Token);

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }
}
