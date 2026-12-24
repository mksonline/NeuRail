using System.Net;
using System.Net.Http.Json;
using System.Text;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>What a named ontology's save refuses (R6.11, M20): more than the caps, and a Confidential label that went with its detail coming back lower.</summary>
public sealed class OntologySaveApiTests : IAsyncLifetime
{
    private const string Empty = "name: Sales\nclasses: {}\n";

    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // One thing on customers with details of its own names.
    private static string Customer(string thing, params (string Detail, string Annotations)[] details)
    {
        var text = new StringBuilder($"name: Sales\nclasses:\n  {thing}:\n    slots: [{string.Join(", ", details.Select(each => each.Detail))}]\n    annotations: {{ neurail.source: Invoices, neurail.table: customers }}\nslots:\n");
        foreach (var (detail, annotations) in details)
        {
            text.Append("  ").Append(detail).Append(":\n    annotations: { ").Append(annotations).Append(" }\n");
        }

        return text.ToString();
    }

    private static string Things(int count) => $"name: Sales\nclasses:\n{string.Concat(Enumerable.Range(0, count).Select(i => $"  C{i}: {{}}\n"))}";

    private static string Details(int count) => $"name: Sales\nclasses: {{ A: {{}} }}\nslots:\n{string.Concat(Enumerable.Range(0, count).Select(i => $"  s{i}: {{}}\n"))}";

    // One thing with 1,000 details, and others that inherit them all.
    private static string Inheriting(int things) =>
        $"name: Sales\nclasses:\n  Base: {{ slots: [{string.Join(", ", Enumerable.Range(0, 1_000).Select(i => $"s{i}"))}] }}\n{string.Concat(Enumerable.Range(1, things - 1).Select(i => $"  C{i}: {{ is_a: Base }}\n"))}"
        + $"slots:\n{string.Concat(Enumerable.Range(0, 1_000).Select(i => $"  s{i}: {{}}\n"))}";

    [Fact]
    public async Task Update_MoreThingsThanAllowed_IsRefused() => await OnlyTheFirstSavesAsync(Things(OntologyLimits.MaxClasses), Things(OntologyLimits.MaxClasses + 1), "501 classes");

    [Fact]
    public async Task Update_MoreDetailsThanAllowed_IsRefused() => await OnlyTheFirstSavesAsync(Details(OntologyLimits.MaxSlots), Details(OntologyLimits.MaxSlots + 1), "2,001 slots");

    [Fact]
    public async Task Update_MoreInheritedDetailsThanAllowed_IsRefused() => await OnlyTheFirstSavesAsync(Inheriting(20), Inheriting(21), "more than 20,000 details");

    private async Task OnlyTheFirstSavesAsync(string fits, string tooMuch, string why)
    {
        var created = await CreateAsync(Empty);

        var refused = await PutAsync(created, tooMuch);
        var saved = await PutAsync(created, fits);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(why, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task Get_OverACap_StillOpens()
    {
        var created = await CreateAsync(Empty);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            await db.Ontologies.IgnoreQueryFilters().ExecuteUpdateAsync(set => set.SetProperty(row => row.Document, Inheriting(21)), Ct);
        }

        var opened = await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{created.Id}", Ct);
        var list = await _client.GetAsync("api/v1/ontologies", Ct);

        Assert.Equal(Inheriting(21), opened!.Document);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(opened, Inheriting(21))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(opened, Inheriting(20))).StatusCode);
    }

    [Fact]
    public async Task Update_ASecretAfterManyOtherErrors_IsRefused()
    {
        var created = await CreateAsync(Empty);
        var noise = string.Concat(Enumerable.Range(0, OntologyLimits.MaxIssues + 50).Select(i => $"  \"bad\\tname {i}\": {{}}\n"));

        var response = await PutAsync(created, $"name: Sales\ndescription: \"Server=db;Database=x;User Id=app;Password=hunter2-hunter2\"\nclasses:\n{noise}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_LabelRemovedThenLower_AsksForAReason()
    {
        var created = await CreateAsync(Customer("Customer", ("id", "neurail.sensitivity: internal"), ("note", "neurail.sensitivity: confidential")));
        var removed = await SaveAsync(created, Customer("Customer", ("id", "neurail.sensitivity: internal")));
        var unrelated = await SaveAsync(removed, Customer("Customer", ("id", "neurail.sensitivity: internal"), ("city", "neurail.sensitivity: internal")));

        var lower = await PutAsync(unrelated, Customer("Customer", ("id", "neurail.sensitivity: internal"), ("note", "neurail.sensitivity: internal")));
        var asItWas = await PutAsync(unrelated, Customer("Customer", ("id", "neurail.sensitivity: internal"), ("note", "neurail.sensitivity: confidential")));

        Assert.Equal(HttpStatusCode.BadRequest, lower.StatusCode);
        Assert.Contains("Customer.note confidential → internal", await lower.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, asItWas.StatusCode);
    }

    [Fact]
    public async Task Update_LabelRemovedThenLowerWithReason_SavesAndAudits()
    {
        var created = await CreateAsync(Customer("Customer", ("note", "neurail.sensitivity: confidential")));
        var removed = await SaveAsync(created, Empty);
        var lower = Customer("Customer", ("note", "neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: only test data }"));

        var saved = await SaveAsync(removed, lower);
        // Said once: the next save doesn't ask, or audit, again.
        await SaveAsync(saved, lower.Replace("name: Sales", "name: Sales2", StringComparison.Ordinal));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        Assert.Equal(["Sales: Customer.note confidential → internal (only test data)"], await db.AuditEvents.IgnoreQueryFilters().Where(row => row.Type == AuditEventTypes.OntologySensitivityLowered).Select(row => row.Subject).ToListAsync(Ct));
        Assert.Null((await db.Ontologies.IgnoreQueryFilters().SingleAsync(Ct)).RemovedLabels);
    }

    [Theory]
    [InlineData("Client", "remark", "neurail.column: NOTE, neurail.sensitivity: internal", "Client.remark")]
    [InlineData("Customer", "note", "neurail.column: note2, neurail.sensitivity: internal", "Customer.note")]
    public async Task Update_LabelRemovedThenRenamedAndLower_AsksForAReason(string thing, string detail, string annotations, string named)
    {
        var created = await CreateAsync(Customer("Customer", ("note", "neurail.sensitivity: confidential")));
        var removed = await SaveAsync(created, Empty);

        var response = await PutAsync(removed, Customer(thing, (detail, annotations)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"{named} confidential → internal", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Peek_LabelRemovedAndDetailBackUnsaved_IsMasked()
    {
        await CreateDatabaseAsync();
        var removed = await SaveAsync(await CreateAsync(Customer("Customer", ("note", "neurail.sensitivity: confidential"))), Empty);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{removed.Id}/peek", new { document = Customer("Customer", ("note", "neurail.sensitivity: internal")), format = "yaml", thing = "Customer" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("note", text, StringComparison.Ordinal);
        Assert.DoesNotContain("owes us", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_EmptiedOntology_PutsTheLabelBack()
    {
        await CreateDatabaseAsync();
        var created = await CreateAsync(Customer("Customer", ("note", "neurail.sensitivity: confidential")));
        var emptied = await SaveAsync(created, Empty);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{emptied.Id}/refresh-suggestions", new OntologyRefreshDto([new("Invoices")]), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = OntologySerializer.Read((await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Document).Document!;
        var thing = Assert.Single(refreshed.Classes.Keys);
        Assert.Equal("confidential", refreshed.SlotOf(thing, "note")!.Annotation(OntologyAnnotations.Sensitivity));
        Assert.Null(refreshed.SlotOf(thing, "city")!.Annotation(OntologyAnnotations.Sensitivity));
    }

    private async Task<OntologyDto> CreateAsync(string document)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, document), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private Task<HttpResponseMessage> PutAsync(OntologyDto ontology, string document) =>
        _client.PutAsJsonAsync($"api/v1/ontologies/{ontology.Id}", new OntologyInputDto(ontology.Name, null, OntologyFormat.Yaml, document, ontology.Version), Ct);

    private async Task<OntologyDto> SaveAsync(OntologyDto ontology, string document)
    {
        var response = await PutAsync(ontology, document);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private async Task CreateDatabaseAsync()
    {
        var folder = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(folder);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Join(folder, "invoices.db"), Pooling = false }.ToString()))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE customers (id INTEGER PRIMARY KEY, city TEXT, note TEXT); INSERT INTO customers VALUES (1, 'Pune', 'owes us');";
            await command.ExecuteNonQueryAsync(Ct);
        }

        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".db"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        var database = new CredentialInputDto(
            "Invoices", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
    }
}
