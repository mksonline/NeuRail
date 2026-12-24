using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The ontology endpoints (DEC-069, plan §5): create, save with a version, delete refused while used, usage, import and
/// export in YAML or JSON, the server check and refresh-suggestions; limits, secrets, audit, and the M11.2b demo.
/// </summary>
public sealed class OntologyApiTests : IAsyncLifetime
{
    private const string Sales = """
        id: https://neurail.local/onto/sales
        name: Sales
        classes:
          Customer:
            slots: [id, name]
            annotations: { neurail.source: Invoices, neurail.table: customers, neurail.status: confirmed }
        slots:
          id: { identifier: true, range: integer }
          name: {}
        """;

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Create_ValidDocument_Returns201AndAudits()
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Sales", "What we sell", OntologyFormat.Yaml, Sales), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ontology = (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        Assert.Equal(("Sales", "What we sell", OntologyFormat.Yaml, Sales, 1), (ontology.Name, ontology.Description, ontology.Format, ontology.Document, ontology.Version));
        Assert.Equal($"/api/v1/ontologies/{ontology.Id}", response.Headers.Location?.OriginalString);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologyCreated, "Sales"));
    }

    [Fact]
    public async Task Create_EmptyDocument_StartsAnEmptyOntologyNamedAfterIt()
    {
        var ontology = await CreateAsync("Blank", string.Empty);

        var read = OntologySerializer.Read(ontology.Document);
        Assert.Equal(("Blank", 0), (read.Document!.Name, read.Document.Classes.Count));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1st")]
    [InlineData("has space")]
    public async Task Create_InvalidName_Is400(string name)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto(name, null, OntologyFormat.Yaml, Sales), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_NameTakenInAnotherCase_Is400()
    {
        await CreateAsync("Sales", Sales);

        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("sales", null, OntologyFormat.Yaml, Sales), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_DocumentOverTheLimit_Is400()
    {
        var huge = "name: Big\ndescription: " + new string('x', OntologyLimits.MaxBytes) + "\n";

        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Big", null, OntologyFormat.Yaml, huge), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "document");
    }

    [Fact]
    public async Task Create_UnreadableDocument_Is400WithTheCode()
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Broken", null, OntologyFormat.Json, "{ \"name\": "), Ct);

        var problem = await ProjectApiTests.AssertProblemAsync(response, "document");
        Assert.Contains(IssueCodes.OntologyUnreadable, problem.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_SecretInAnAnnotation_Is400AndNothingIsStored()
    {
        var leaky = Sales.Replace("neurail.table: customers", "neurail.table: \"Server=db;User Id=sa;Password=Hunter2Hunter2\"", StringComparison.Ordinal);

        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Leaky", null, OntologyFormat.Yaml, leaky), Ct);

        var problem = await ProjectApiTests.AssertProblemAsync(response, "document");
        Assert.Contains(IssueCodes.OntologySecret, problem.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Hunter2", problem.ToString(), StringComparison.Ordinal);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Ontologies.IgnoreQueryFilters().AnyAsync(Ct));
    }

    [Fact]
    public async Task Create_OverTheCap_Is400()
    {
        await _factory.ChangeInWorkspaceAsync(await WorkspaceAsync(), async db =>
        {
            db.Ontologies.AddRange(Enumerable.Range(0, Web.Api.OntologyEndpoints.MaxPerWorkspace).Select(i => new OntologyRecord { Name = $"O{i}", Document = "{}" }));
            await db.SaveChangesAsync(Ct);
        });

        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("OneMore", null, OntologyFormat.Yaml, Sales), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task List_SearchAndCounts_ServesThePage()
    {
        await CreateAsync("Sales", Sales);
        await CreateAsync("Blank", string.Empty);

        var page = (await _client.GetFromJsonAsync<OntologyPageDto>("api/v1/ontologies?search=sal", Ct))!;

        var only = Assert.Single(page.Items);
        Assert.Equal(("Sales", 1, 0, false), (only.Name, only.Things, only.Drafts, only.HasSuggested));
        Assert.Equal(400, (int)(await _client.GetAsync("api/v1/ontologies?pageSize=0", Ct)).StatusCode);
    }

    [Fact]
    public async Task Update_WithTheVersionOpened_SavesAndAudits()
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales + "\ndescription: Saved\n", created.Version), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        Assert.Equal((2, "ada@neurail.test"), (saved.Version, saved.UpdatedBy));
        Assert.True(await AuditedAsync(AuditEventTypes.OntologyUpdated, "Sales"));
    }

    [Fact]
    public async Task Update_OlderVersion_Is409AndKeepsTheNewer()
    {
        var created = await CreateAsync("Sales", Sales);
        await SaveAsync(created, Sales + "\ndescription: First\n");

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales + "\ndescription: Second\n", created.Version), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var stored = (await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct))!;
        Assert.Contains("First", stored.Document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PutLayout_Valid_Is204AndGetReturnsItAndTheVersionStays()
    {
        var created = await CreateAsync("Sales", Sales);
        Assert.Null(created.Layout);
        var layout = OntologyLayout.Empty.With("Customer", new ThingPlace(240, 96, 5));

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}/layout", new OntologyLayoutDto(layout.Write()), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var stored = (await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct))!;
        Assert.Equal(new ThingPlace(240, 96, 5), OntologyLayout.Read(stored.Layout).Things["Customer"]);
        Assert.Equal((created.Version, created.UpdatedAt), (stored.Version, stored.UpdatedAt));
        Assert.False(await AuditedAsync(AuditEventTypes.OntologyUpdated, "Sales"));

        // Someone who opened it before the move can still save.
        await SaveAsync(created, Sales + "\ndescription: After the move\n");
        stored = (await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct))!;
        Assert.Equal(5, OntologyLayout.Read(stored.Layout).Things["Customer"].Colour);
    }

    [Fact]
    public async Task PutLayout_AnotherWorkspace_Is404AndChangesNothing()
    {
        var created = await CreateAsync("Sales", Sales);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PutAsJsonAsync($"api/v1/ontologies/{created.Id}/layout", new OntologyLayoutDto(OntologyLayout.Empty.With("Customer", new ThingPlace(0, 0, 0)).Write()), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct))!.Layout);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"version":1,"things":{"Customer":{"x":0,"y":0,"colour":"url(https://evil.example)"}}}""")]
    [InlineData("""{"version":1,"things":{},"style":"position:fixed"}""")]
    public async Task PutLayout_Invalid_Is400(string layout)
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}/layout", new OntologyLayoutDto(layout), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "layout");
        Assert.Null((await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct))!.Layout);
    }

    [Fact]
    public async Task PutLayout_TooLarge_Is400()
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}/layout", new OntologyLayoutDto(new string(' ', OntologyLayout.MaxBytes) + "{}"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "layout");
    }

    [Fact]
    public async Task Update_WithoutVersion_Is400()
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "version");
    }

    [Fact]
    public async Task Update_LoweredSensitivity_IsAuditedWithFromToAndWhy()
    {
        var labelled = Sales.Replace("  name: {}", "  name:\n    annotations: { neurail.sensitivity: confidential }", StringComparison.Ordinal);
        var created = await CreateAsync("Sales", labelled);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales, created.Version, Reason: "names are public"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologySensitivityLowered, "Sales: Customer.name confidential → internal (names are public)"));
    }

    [Fact]
    public async Task Update_LoweredWithoutAReason_Is400_WithTheOverridesReason_IsAudited()
    {
        var labelled = Sales.Replace("  name: {}", "  name:\n    annotations: { neurail.sensitivity: confidential }", StringComparison.Ordinal);
        var created = await CreateAsync("Sales", labelled);
        var overridden = Sales.Replace("  name: {}", "  name:\n    annotations:\n      neurail.sensitivity: internal\n      neurail.sensitivity_override: { from: confidential, reason: shown on invoices }", StringComparison.Ordinal);

        var refused = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales, created.Version), Ct);
        var saved = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, overridden, created.Version), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Customer.name confidential → internal", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologySensitivityLowered, "Sales: Customer.name confidential → internal (shown on invoices)"));
    }

    [Fact]
    public async Task Update_RenamingADetailToDropItsLabel_IsStillALowering()
    {
        var labelled = Sales.Replace("  name: {}", "  name:\n    annotations: { neurail.sensitivity: confidential }", StringComparison.Ordinal);
        var created = await CreateAsync("Sales", labelled);
        var renamed = Sales.Replace("[id, name]", "[id, label]", StringComparison.Ordinal).Replace("  name: {}", "  label:\n    annotations: { neurail.column: name }", StringComparison.Ordinal);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, renamed, created.Version), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Customer.label confidential → internal", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_LoweringALinksColumn_IsALowering()
    {
        // A link's key column can hold something sensitive too; lowering it needs a reason like any detail (M12e).
        const string Linked = """
            id: https://neurail.local/onto/sales
            name: Sales
            classes:
              Customer:
                slots: [id]
                annotations: { neurail.source: Invoices, neurail.table: customers, neurail.status: confirmed }
              Invoice:
                slots: [id, customer]
                annotations: { neurail.source: Invoices, neurail.table: invoices, neurail.status: confirmed }
            slots:
              id: { identifier: true, range: integer }
              customer:
                range: Customer
                annotations: { neurail.column: customer_id, neurail.sensitivity: confidential }
            """;
        var created = await CreateAsync("Sales", Linked);
        var lowered = Linked.Replace("neurail.sensitivity: confidential", "neurail.sensitivity: internal", StringComparison.Ordinal);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, lowered, created.Version), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Invoice.customer confidential → internal", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateOrImport_ALabelBelowWhatItsNameSuggests_IsAuditedAsALowering(bool import)
    {
        // An override that arrives with a new document is audited like one made in a save (M12e).
        var overridden = Sales.Replace("[id, name]", "[id, name, email]", StringComparison.Ordinal)
            .Replace("  name: {}", "  name: {}\n  email:\n    annotations:\n      neurail.sensitivity: public\n      neurail.sensitivity_override: { from: confidential, reason: shared inbox }", StringComparison.Ordinal);

        var response = import
            ? await _client.PostAsJsonAsync("api/v1/ontologies/import", new OntologyImportDto("Sales.yaml", overridden), Ct)
            : await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, overridden), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologySensitivityLowered, "Sales: Customer.email confidential → public (shared inbox)"));
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().CountAsync(row => row.Type == AuditEventTypes.OntologySensitivityLowered, Ct));
    }

    [Fact]
    public async Task Update_Reset_IsAuditedAsAReset()
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{created.Id}", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Sales, created.Version, Reset: "thing Customer"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologyReset, "Sales: thing Customer"));
    }

    [Fact]
    public async Task Delete_Unused_Is204AndAudits()
    {
        var created = await CreateAsync("Sales", Sales);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/ontologies/{created.Id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/ontologies/{created.Id}", Ct)).StatusCode);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologyDeleted, "Sales"));
    }

    [Fact]
    public async Task Delete_UsedByAWorkflow_Is409ListingItAndKeepsTheOntology()
    {
        var created = await CreateAsync("Sales", Sales);
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Quarterly");
        await _factory.SetWorkflowDocumentAsync(project, "{\"name\":\"Main\",\"widgets\":[{\"properties\":{\"ontology\":\"$onto:Sales\"}}]}");

        var response = await _client.DeleteAsync($"api/v1/ontologies/{created.Id}", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(["Quarterly · Main"], problem.GetProperty("workflows").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"api/v1/ontologies/{created.Id}", Ct)).StatusCode);
        var usage = (await _client.GetFromJsonAsync<OntologyUsageDto>($"api/v1/ontologies/{created.Id}/usage", Ct))!;
        Assert.Equal(["Quarterly · Main"], usage.Workflows);
    }

    [Fact]
    public async Task Export_OtherFormat_RoundTripsWithoutChange()
    {
        var created = await CreateAsync("Sales", OntologySerializer.Write(OntologySerializer.Read(Sales).Document!, OntologyFormat.Yaml));

        var json = await _client.GetAsync($"api/v1/ontologies/{created.Id}/export?format=json", Ct);
        var yaml = await _client.GetAsync($"api/v1/ontologies/{created.Id}/export", Ct);

        Assert.Equal(("application/json", "sales.ontology.json"), (json.Content.Headers.ContentType?.MediaType, json.Content.Headers.ContentDisposition?.FileName));
        Assert.Equal(("application/yaml", "sales.ontology.yaml"), (yaml.Content.Headers.ContentType?.MediaType, yaml.Content.Headers.ContentDisposition?.FileName));
        var back = OntologySerializer.Write(OntologySerializer.Read(await json.Content.ReadAsStringAsync(Ct), OntologyFormat.Json).Document!, OntologyFormat.Yaml);
        Assert.Equal(created.Document, back);
        Assert.Equal(created.Document, await yaml.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"api/v1/ontologies/{created.Id}/export?format=xml", Ct)).StatusCode);
    }

    [Fact]
    public async Task Import_JsonFile_CreatesItNamedByTheDocumentAndAudits()
    {
        var json = TestKit.Fixtures.ReadOntology("minimal.ontology.json");

        var response = await _client.PostAsJsonAsync("api/v1/ontologies/import", new OntologyImportDto("minimal.ontology.json", json), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ontology = (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        Assert.Equal(OntologyFormat.Json, ontology.Format);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologyImported, ontology.Name));
    }

    [Theory]
    [InlineData("notes.txt", "name: x", "fileName")]
    [InlineData("bad.yaml", "name: [x", "content")]
    public async Task Import_BadFile_Is400(string fileName, string content, string field)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies/import", new OntologyImportDto(fileName, content), Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task Check_TypoInARange_ShowsFch7101WithItsPosition()
    {
        var typo = Sales.Replace("range: integer", "range: integr", StringComparison.Ordinal);

        var result = await CheckAsync(new OntologyCheckDto(typo, OntologyFormat.Yaml));

        var issue = Assert.Single(result.Issues, each => each.Issue.Code == IssueCodes.OntologyUndefinedRange);
        Assert.Equal(("slots.id.range", 8), (issue.Issue.Path, issue.Span?.Line));
        Assert.Contains("integer", issue.Issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_SourceThatDoesNotExist_WarnsFch7107()
    {
        var result = await CheckAsync(new OntologyCheckDto(Sales, OntologyFormat.Yaml));

        Assert.Contains(result.Issues, each => each.Issue.Code == IssueCodes.OntologyUnknownSource && each.Issue.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public async Task Check_OntologyOfAnotherWorkspace_Is404()
    {
        var created = await CreateAsync("Sales", Sales);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync("api/v1/ontologies/check", new OntologyCheckDto(Sales, OntologyFormat.Yaml, created.Id), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CheckReport_Sarif_HasTheLoweredLabelWithItsPosition()
    {
        const string lowered = """
            id: https://neurail.local/onto/sales
            name: Sales
            classes:
              Customer:
                slots: [id, email]
                annotations: { neurail.source: Invoices, neurail.table: customers, neurail.status: confirmed }
            slots:
              id: { identifier: true, range: integer }
              email:
                annotations:
                  neurail.sensitivity: internal
                  neurail.sensitivity_override: { from: confidential, reason: Only test data }
            """;
        var created = await CreateAsync("Sales", lowered.ReplaceLineEndings("\n"));

        var response = await _client.GetAsync($"api/v1/ontologies/{created.Id}/check-report", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("application/sarif+json", "sales.check.sarif"), (response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentDisposition?.FileName));
        var sarif = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("2.1.0", (string?)sarif["version"]);
        var run = sarif["runs"]![0]!;
        Assert.Equal("NeuRail ontology check", (string?)run["tool"]!["driver"]!["name"]);
        var result = run["results"]!.AsArray().Single(each => (string?)each!["ruleId"] == IssueCodes.SensitivityLowered)!;
        Assert.Equal("warning", (string?)result["level"]);
        Assert.Contains("Only test data", (string?)result["message"]!["text"], StringComparison.Ordinal);
        var location = result["locations"]![0]!;
        Assert.Equal("sales.ontology.yaml", (string?)location["physicalLocation"]!["artifactLocation"]!["uri"]);
        Assert.True((int)location["physicalLocation"]!["region"]!["startLine"]! > 1);
        Assert.Equal("slots.email.annotations.neurail.sensitivity_override", (string?)location["logicalLocations"]![0]!["fullyQualifiedName"]);
        Assert.Contains(run["tool"]!["driver"]!["rules"]!.AsArray(), rule => (string?)rule!["id"] == IssueCodes.SensitivityLowered);
    }

    [Fact]
    public async Task CheckReport_Json_ListsTheIssues()
    {
        var created = await CreateAsync("Sales", Sales);

        var response = await _client.GetAsync($"api/v1/ontologies/{created.Id}/check-report?format=JSON", Ct);

        Assert.Equal(("application/json", "sales.check.json"), (response.Content.Headers.ContentType?.MediaType, response.Content.Headers.ContentDisposition?.FileName));
        var report = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("sales.ontology.yaml", (string?)report["file"]);
        var issue = report["issues"]!.AsArray().First(each => (string?)each!["code"] == IssueCodes.OntologyUnknownSource)!;
        Assert.Equal("warning", (string?)issue["severity"]);
        Assert.NotNull((string?)issue["recommendation"]);
    }

    [Fact]
    public async Task CheckReport_BadFormatOrAnotherWorkspace_IsRefused()
    {
        var created = await CreateAsync("Sales", Sales);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"api/v1/ontologies/{created.Id}/check-report?format=xml", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/ontologies/{created.Id}/check-report", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/ontologies/{Guid.NewGuid()}/check-report?format=sarif", Ct)).StatusCode);
    }

    [Fact]
    public async Task Refresh_BadSources_Is400()
    {
        var created = await CreateAsync("Sales", string.Empty);

        var none = await _client.PostAsJsonAsync($"api/v1/ontologies/{created.Id}/refresh-suggestions", new OntologyRefreshDto([]), Ct);
        var unknown = await _client.PostAsJsonAsync($"api/v1/ontologies/{created.Id}/refresh-suggestions", new OntologyRefreshDto([new("Nowhere")]), Ct);

        await ProjectApiTests.AssertProblemAsync(none, "sources");
        await ProjectApiTests.AssertProblemAsync(unknown, "sources");
    }

    // The M11.2b demo, by API: Refresh suggestions from invoices.db drafts Customer and Invoice; a query on a thing
    // that is still a draft is refused; once confirmed, the same query passes.
    [Fact]
    public async Task Demo_RefreshFromInvoicesDb_DraftsCustomerAndInvoice_AndAQueryOnADraftIsRefused()
    {
        await CreateInvoicesDatabaseAsync();
        var created = await CreateAsync("Billing", string.Empty);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{created.Id}/refresh-suggestions", new OntologyRefreshDto([new("Invoices")]), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var suggested = OntologySerializer.Read(refreshed.Suggested!).Document!;
        Assert.Equal(["Customer", "Invoice"], suggested.Classes.Keys);
        Assert.All(suggested.Classes.Values, thing => Assert.False(thing.IsConfirmed));
        Assert.Equal(("Customer", "customer_id"), (suggested.SlotOf("Invoice", "customer")!.Range, suggested.SlotOf("Invoice", "customer")!.Annotation(OntologyAnnotations.Column)));
        var document = OntologySerializer.Read(refreshed.Document).Document!;
        Assert.Equal(["Customer", "Invoice"], document.Classes.Keys);
        Assert.True(await AuditedAsync(AuditEventTypes.OntologySuggestionsRefreshed, "Billing"));

        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Billing report");
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                new WidgetNode
                {
                    Id = "customers",
                    Type = "flowchemy.data-table",
                    Version = 1,
                    Position = new Position(0, 0),
                    Properties = new JsonObject { ["connection"] = "Invoices", ["query"] = "SELECT name FROM customers", ["ontology"] = "$onto:Billing" },
                },
            ],
        };
        var draft = await WorkflowCheckAsync(project, workflow);
        Assert.Contains(draft.Issues, issue => issue.Issue.Code == IssueCodes.QueryOutsideOntology && issue.Issue.Severity == IssueSeverity.Error);

        var confirmed = document with
        {
            Classes = document.Classes.SetItem("Customer", document.Classes["Customer"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Confirmed)),
        };
        await SaveAsync(refreshed, OntologySerializer.Write(confirmed, OntologyFormat.Yaml));
        var allowed = await WorkflowCheckAsync(project, workflow);
        Assert.DoesNotContain(allowed.Issues, issue => issue.Issue.Code is IssueCodes.QueryOutsideOntology or IssueCodes.OntologyNotFound);

        // Turned off on its source, it is used nowhere (R6.12): Check says so before a run does.
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            db.SourceEdits.Add(new SourceEdit
            {
                Id = Guid.NewGuid(),
                WorkspaceId = await db.Ontologies.IgnoreQueryFilters().Where(row => row.Id == created.Id).Select(row => row.WorkspaceId).SingleAsync(Ct),
                Source = "INVOICES",
                Table = "CUSTOMERS",
                Object = "customers",
                SourceName = "Invoices",
                Name = "customers",
                Edits = """{"columns":{"name":{"status":"hidden"}}}""",
                Version = 1,
            });
            await db.SaveChangesAsync(Ct);
        }

        var off = await WorkflowCheckAsync(project, workflow);
        Assert.Contains(off.Issues, issue => issue.Issue.Code == IssueCodes.QueryOutsideOntology && issue.Issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public async Task Check_WorkflowNamingAMissingOntology_ShowsFch5014()
    {
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Orphan");
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "t", Type = "flowchemy.data-table", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["ontology"] = "$onto:Gone" } }],
        };

        var result = await WorkflowCheckAsync(project, workflow);

        var issue = Assert.Single(result.Issues, each => each.Issue.Code == IssueCodes.OntologyNotFound);
        Assert.Equal("widgets[0].properties.ontology", issue.Issue.Path);
    }

    private async Task<OntologyDto> CreateAsync(string name, string document)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto(name, null, OntologyFormat.Yaml, document), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private async Task<OntologyDto> SaveAsync(OntologyDto ontology, string document)
    {
        var response = await _client.PutAsJsonAsync($"api/v1/ontologies/{ontology.Id}", new OntologyInputDto(ontology.Name, null, OntologyFormat.Yaml, document, ontology.Version), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private async Task<OntologyCheckResultDto> CheckAsync(OntologyCheckDto input)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies/check", input, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OntologyCheckResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<CheckResultDto> WorkflowCheckAsync(Guid project, WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/check", new CheckRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<bool> AuditedAsync(string type, string subject)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        return await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == type && row.Subject == subject, Ct);
    }

    private async Task<Guid> WorkspaceAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        return (await db.Users.SingleAsync(user => user.Email == "ada@neurail.test", Ct)).WorkspaceId;
    }

    // invoices.db with customers and invoices joined by a foreign key, in a Data store, and its database credential.
    private async Task CreateInvoicesDatabaseAsync()
    {
        var folder = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(folder);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Join(folder, "invoices.db"), Pooling = false }.ToString()))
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

        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".db"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        var database = new CredentialInputDto(
            "Invoices", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
    }
}
