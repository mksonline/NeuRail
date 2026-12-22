using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Tests.Tables;
using NeuRail.TestKit.Ontology;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Ontologies;

/// <summary>
/// Check on data and Peek where things share a table (R5.7, R5.8): links from a thing to itself, things made from a
/// column, identifiers that repeat, loops, and masking by the strictest label of a column.
/// </summary>
public sealed class OntologySampleThingTests : IAsyncLifetime
{
    private readonly ByteStores _stores = new();
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services.AddScoped<IDocumentStores>(_ => _stores));
        _stores.Files["hr.db"] = HrFiles.Db();
        await using var scope = _host.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
            new CredentialInput("hr-db", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>()), new AuditActor("user-1"), Token);
        Assert.Empty(result.Problems);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task CheckAsync_LinkToItself_MatchesAndCountsTheRowsWithoutAValue()
    {
        var report = await CheckAsync(HrFiles.Ontology);

        var manager = report.Links.Single(link => link.Link == "manager");
        Assert.Equal((11, 11, 1, false), (manager.Checked, manager.Matched, manager.Empty, manager.Always));
        Assert.Empty(report.Issues);
    }

    [Fact]
    public async Task CheckAndPeek_AHostileDocument_StayQuick()
    {
        // 500 things that each inherit 2,000 details of one column: a million details in half a megabyte.
        var details = Enumerable.Range(0, 2_000).Select(i => $"d{i}").ToList();
        var annotations = "annotations: { neurail.source: hr-db, neurail.table: Employees }";
        var yaml = new StringBuilder("name: hostile\nclasses:\n  Base:\n    slots: [").AppendJoin(", ", details).Append("]\n    ").Append(annotations).Append('\n');
        for (var i = 1; i < 500; i++)
        {
            yaml.Append("  T").Append(i).Append(": { is_a: Base, ").Append(annotations).Append(" }\n");
        }

        yaml.Append("slots:\n");
        details.ForEach(detail => yaml.Append("  ").Append(detail).Append(": { annotations: { neurail.column: LastName } }\n"));
        var document = OntologySerializer.Read(yaml.ToString()).Document!;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using var scope = _host.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IOntologySampleChecker>();

        var report = await checker.CheckAsync(document, Token);
        var peek = await checker.PeekAsync(document, "T499", Token);

        Assert.Contains(report.Issues, issue => issue.Message.StartsWith("The check stopped at", StringComparison.Ordinal));
        Assert.Equal(2_000, peek.Rows[0].Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"It took {clock.Elapsed}.");
    }

    [Fact]
    public async Task CheckAsync_LinkToAThingMadeFromItsColumn_AlwaysMatches()
    {
        var report = await CheckAsync(HrFiles.Ontology);

        var designation = report.Links.Single(link => link.Link == "designation");
        Assert.True(designation.Always);
        Assert.Equal(1, designation.Ratio);
    }

    [Fact]
    public async Task CheckAsync_LinkFromAnotherTableToAColumnThing_IsMeasured()
    {
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql() + "CREATE TABLE Offers (Title TEXT); INSERT INTO Offers VALUES ('Engineer'), ('Analyst'), ('Pilot'), (NULL);");
        var document = HrFiles.Ontology with
        {
            Classes = HrFiles.Ontology.Classes.SetItem("Offer", new OntologyClass { Slots = ["offered"], Annotations = HrFiles.Ontology.Classes["Employee"].Annotations.SetItem(OntologyAnnotations.Table, OntologyValue.Of("Offers")) }),
            Slots = HrFiles.Ontology.Slots.SetItem("offered", new OntologySlot { Range = "Designation" }.WithAnnotation(OntologyAnnotations.Column, "Title")),
        };

        var offered = (await CheckAsync(document)).Links.Single(link => link.Link == "offered");

        Assert.Equal((3, 2, 1, false), (offered.Checked, offered.Matched, offered.Empty, offered.Always));
    }

    [Fact]
    public async Task CheckAsync_IdentifierWithARepeat_Warns()
    {
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql() + "INSERT INTO Employees VALUES (104, 'Twin', 'One', 'Analyst', 1, 101), (NULL, 'No', 'Number', 'Analyst', 1, 101);");

        var issue = Assert.Single((await CheckAsync(HrFiles.Ontology)).Issues);

        Assert.Equal((IssueCodes.OntologyIdentifierNotUnique, IssueSeverity.Warning, "classes.Employee.emp_id"), (issue.Code, issue.Severity, issue.Path));
        Assert.Equal("emp_id doesn't say which Employee is which: of 14 rows read, 1 repeat another row's emp_id and 1 has none.", issue.Message);
        Assert.DoesNotContain("104", issue.Message + issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_IdentifiersThatDifferOnlyAsText_AreUnique()
    {
        _stores.Files["codes.csv"] = Encoding.UTF8.GetBytes("EmpID,FirstName\n007,Ana\n7,Bo\na1,Cy\nA1,Di\n");

        Assert.DoesNotContain((await CheckAsync(HrFiles.On("$store:Data", "codes.csv"))).Issues, issue => issue.Code == IssueCodes.OntologyIdentifierNotUnique);
    }

    [Theory]
    [InlineData("UPDATE Employees SET MgrID = 104 WHERE EmpID = 102;", "2 of 12 Employee rows lead back to themselves")]
    [InlineData("UPDATE Employees SET MgrID = 101 WHERE EmpID = 101;", "1 of 12 Employee rows leads back to itself")]
    [InlineData("UPDATE Employees SET MgrID = 112 WHERE EmpID = 101; UPDATE Employees SET MgrID = 106 WHERE EmpID = 102;", "6 of 12 Employee rows lead back to themselves")]
    public async Task CheckAsync_RowsThatFormALoop_Warns(string change, string expected)
    {
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql() + change);

        var issue = Assert.Single((await CheckAsync(HrFiles.Ontology)).Issues);

        Assert.Equal((IssueCodes.OntologySelfLinkLoop, "classes.Employee.manager"), (issue.Code, issue.Path));
        Assert.Equal($"Following manager, {expected}.", issue.Message);
    }

    [Fact]
    public async Task CheckAsync_ThingMadeFromAColumn_CountsItsDistinctValues()
    {
        var few = await CheckAsync(HrFiles.Ontology);
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql(1_200));
        var many = await CheckAsync(HrFiles.Ontology);

        Assert.Equal([new OntologyValueCount("Designation", "Designation", 4, false)], few.Values);
        Assert.Equal([new OntologyValueCount("Designation", "Designation", 6, true)], many.Values);
    }

    // The ontology as NeuRail drafts it from the table alone: no ID, no link, nothing confirmed.
    private const string FreshEmployees = """
        name: hr
        classes:
          Employee:
            slots: [EmpID, FirstName, LastName, Designation, Salary, MgrID]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: draft }
        slots:
          EmpID: { range: integer }
          FirstName: {}
          LastName: {}
          Designation: {}
          Salary: { range: decimal }
          MgrID: { range: integer }
        """;

    [Fact]
    public async Task CheckAsync_FreshEmployees_SuggestsTheIdDesignationAndReportsTo()
    {
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql(60));

        var report = await CheckAsync(OntologySerializer.Read(FreshEmployees).Document!);

        Assert.Equal(
            [
                new OntologySuggestion(OntologySuggestionKind.Identifier, "Employee", "EmpID", null, 60, 60, 0),
                new OntologySuggestion(OntologySuggestionKind.Link, "Employee", "MgrID", "Employee", 59, 9, 59) { NeedsIdentifier = "EmpID" },
                new OntologySuggestion(OntologySuggestionKind.ThingFromColumn, "Employee", "Designation", null, 60, 6, 0),
            ],
            report.Suggestions);
        Assert.Empty(report.TooFewRows);
    }

    [Fact]
    public async Task CheckAsync_Suggestions_HoldNoValueFromTheData()
    {
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql(60));

        var report = await CheckAsync(OntologySerializer.Read(FreshEmployees).Document!);
        var json = System.Text.Json.JsonSerializer.Serialize(report.Suggestions);

        Assert.All(
            HrSample.Rows(60).SelectMany(row => new[] { row.FirstName, row.LastName, row.Designation, $"{row.EmpID}", $"{row.Salary}" }),
            value => Assert.DoesNotContain(value, json, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckAsync_ConfirmedHrOntology_SuggestsNothing()
    {
        var few = await CheckAsync(HrFiles.Ontology);
        _stores.Files["hr.db"] = HrFiles.Db(HrSample.CreateSql(60));
        var enough = await CheckAsync(HrFiles.Ontology);

        Assert.Empty(few.Suggestions);
        Assert.Equal(["Employee"], few.TooFewRows);
        Assert.Empty(enough.Suggestions);
        Assert.Empty(enough.TooFewRows);
    }

    [Fact]
    public async Task PeekAsync_ThingMadeFromAColumn_ShowsThreeDistinctValues()
    {
        var peek = await PeekAsync(HrFiles.Ontology, "Designation");

        Assert.Equal(["Director", "Manager", "Engineer"], peek.Rows.Select(row => Assert.Single(row).Value));
    }

    [Fact]
    public async Task PeekAsync_ColumnAnotherThingMarksConfidential_IsMasked()
    {
        var document = HrFiles.Ontology
            .With("designation_name", slot => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "public"))
            .With("designation", slot => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential"));

        var peek = await PeekAsync(document, "Designation");

        Assert.All(peek.Rows, row => Assert.Equal((OntologyPeekCell.Mask, Sensitivity.Confidential), (row[0].Value, row[0].Sensitivity)));
    }

    [Fact]
    public async Task CheckAsync_ConfidentialIdentifier_IsMaskedInTheLinksValueToo()
    {
        var report = await CheckAsync(HrFiles.Ontology.With("emp_id", slot => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential")));

        var pair = report.Links.Single(link => link.Link == "manager").Pair!;
        Assert.Equal((OntologyPeekCell.Mask, OntologyPeekCell.Mask), (pair[0].Value, pair[1].Value));
    }

    private async Task<OntologySampleReport> CheckAsync(OntologyDocument document)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOntologySampleChecker>().CheckAsync(document, Token);
    }

    private async Task<OntologyPeek> PeekAsync(OntologyDocument document, string thing)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOntologySampleChecker>().PeekAsync(document, thing, Token);
    }
}
