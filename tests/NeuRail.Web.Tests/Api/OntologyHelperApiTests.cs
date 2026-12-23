using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The Data Map's helper endpoints (M11.2c): check on data, Peek with masking, and the helper model reading a sentence;
/// workspace scope, input checks, and the M11.2c demo's 97% match by API.
/// </summary>
public sealed class OntologyHelperApiTests : IAsyncLifetime
{
    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public OntologyHelperApiTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Samples_InvoicesToCustomers_Measures97PercentAndListsIssues()
    {
        var (id, document) = await DraftAsync();

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/samples", new OntologySampleDto(document, OntologyFormat.Yaml), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<OntologySampleReport>(JsonSerializerOptions.Web, Ct))!;
        var link = Assert.Single(report.Links);
        Assert.Equal(("Invoice", "Customer", 100, 97), (link.Thing, link.Target, link.Checked, link.Matched));
    }

    [Fact]
    public async Task Peek_Customer_ShowsThreeRowsWithTheEmailMasked()
    {
        var (id, document) = await DraftAsync();

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto(document, OntologyFormat.Yaml, "Customer"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var peek = (await response.Content.ReadFromJsonAsync<OntologyPeek>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal(3, peek.Rows.Count);
        Assert.All(peek.Rows, row => Assert.Contains(row, cell => cell.Detail == "email" && cell.Value == OntologyPeekCell.Mask));
        Assert.DoesNotContain("@acme.test", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Peek_ALabelLoweredButNotSaved_StillMasks()
    {
        var (id, document) = await DraftAsync();
        var read = OntologySerializer.Read(document, OntologyFormat.Yaml).Document!;
        var email = read.Slots.Find("email") ?? new OntologySlot();
        var lowered = OntologySerializer.Write(
            read with { Slots = read.Slots.SetItem("email", email.WithAnnotation(OntologyAnnotations.Sensitivity, "public")) }, OntologyFormat.Yaml);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto(lowered, OntologyFormat.Yaml, "Customer"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("@acme.test", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Samples_ALabelLoweredButNotSaved_StillMasksThePair()
    {
        // The pair shows a customer's row, and the link's own value, which is the customer's id.
        var (_, document) = await DraftAsync();
        var read = OntologySerializer.Read(document, OntologyFormat.Yaml).Document!;
        var key = read.SlotNamesOf("Customer").Single(detail => read.SlotOf("Customer", detail)!.Identifier == true);
        string With(string label) => OntologySerializer.Write(
            read with
            {
                Slots = read.Slots
                    .SetItem("email", (read.Slots.Find("email") ?? new OntologySlot()).WithAnnotation(OntologyAnnotations.Sensitivity, label))
                    .SetItem(key, read.Slots[key].WithAnnotation(OntologyAnnotations.Sensitivity, label)),
            },
            OntologyFormat.Yaml);
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Guarded", null, OntologyFormat.Yaml, With("confidential")), Ct);
        var id = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Id;

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/samples", new OntologySampleDto(With("public"), OntologyFormat.Yaml), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var pair = Assert.Single((await response.Content.ReadFromJsonAsync<OntologySampleReport>(JsonSerializerOptions.Web, Ct))!.Links).Pair!;
        Assert.Equal(OntologyPeekCell.Mask, pair[0].Value);
        Assert.Equal(OntologyPeekCell.Mask, pair.Single(cell => cell.Detail == key).Value);
        Assert.DoesNotContain("@acme.test", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public", "public", true)]
    [InlineData("confidential", "public", false)]
    [InlineData("public", "confidential", false)]
    public async Task Samples_ALabelLoweredButNotSaved_IsNeverSuggested(string savedLink, string savedKey, bool isSuggested)
    {
        // The invoice's customer number, and the ID it would point at: Confidential in the saved ontology, Public in the sent one.
        var (_, document) = await DraftAsync();
        var read = OntologySerializer.Read(document, OntologyFormat.Yaml).Document!;
        var link = read.SlotNamesOf("Invoice").Single(detail => read.IsLink(read.SlotOf("Invoice", detail)!));
        var invoice = read.Classes["Invoice"];
        var key = read.SlotNamesOf("Customer").Single(detail => read.SlotOf("Customer", detail)!.Identifier == true);
        string With(string linkLabel, string keyLabel) => OntologySerializer.Write(
            read with
            {
                Classes = read.Classes.SetItem("Invoice", invoice with { Slots = [.. invoice.Slots.Select(slot => slot == link ? "customer_id" : slot)] }),
                Slots = read.Slots
                    .SetItem("customer_id", new OntologySlot().WithAnnotation(OntologyAnnotations.Sensitivity, linkLabel))
                    .SetItem(key, read.Slots[key].WithAnnotation(OntologyAnnotations.Sensitivity, keyLabel)),
            },
            OntologyFormat.Yaml);
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Lowered", null, OntologyFormat.Yaml, With(savedLink, savedKey)), Ct);
        var id = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Id;

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/samples", new OntologySampleDto(With("public", "public"), OntologyFormat.Yaml), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = (await response.Content.ReadFromJsonAsync<OntologySampleReport>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal(isSuggested, report.Suggestions.Any(each => each.Kind == OntologySuggestionKind.Link && each.Detail == "customer_id" && each.Target == "Customer"));
    }

    [Fact]
    public async Task Peek_AThingNotSavedYet_IsMaskedByTheSavedLabelOfItsColumn()
    {
        // A new thing reading customers.email as a Public "contact" shows nothing more until it is saved (M12e).
        var (id, document) = await DraftAsync();
        var read = OntologySerializer.Read(document, OntologyFormat.Yaml).Document!;
        var customer = read.Classes.Find("Customer")!;
        var email = read.Slots.Find("email") ?? new OntologySlot();
        var contact = email.WithAnnotation(OntologyAnnotations.Column, "email").WithAnnotation(OntologyAnnotations.Sensitivity, "public");
        var sent = OntologySerializer.Write(
            read with
            {
                Classes = read.Classes.SetItem("Buyer", customer with { Slots = [.. customer.Slots.Select(slot => slot == "email" ? "contact" : slot)] }),
                Slots = read.Slots.SetItem("contact", contact),
            },
            OntologyFormat.Yaml);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto(sent, OntologyFormat.Yaml, "Buyer"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var peek = (await response.Content.ReadFromJsonAsync<OntologyPeek>(JsonSerializerOptions.Web, Ct))!;
        Assert.Equal(3, peek.Rows.Count);
        Assert.All(peek.Rows, row => Assert.Contains(row, cell => cell.Detail == "contact" && cell.Value == OntologyPeekCell.Mask));
        Assert.DoesNotContain("@acme.test", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    // Through a real folder store: each of these opens the file hr/staff.csv that the saved label names.
    [Theory]
    [InlineData("$store:Files", "/hr/staff.csv")]
    [InlineData("$store:Files", "hr\\staff.csv")]
    [InlineData("$store:Files", "/ hr/staff.csv")]
    [InlineData("the $STORE:files", "hr/staff.csv")]
    public async Task SavedLabelOfAStoresFile_TheFileWrittenAnotherWay_StillHolds(string source, string path)
    {
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Files", "hr"));
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Files", "hr", "staff.csv"), "id,notes\n1,on leave\n2,on leave\n", Ct);
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Files", "visits.csv"), "visit,staff\n10,1\n11,2\n", Ct);
        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Files", null, DocumentStoreKind.Local, "Documents", "Files", true, false, [".csv"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Staffing", null, OntologyFormat.Yaml, Document("Staff", "$store:Files", "hr/staff.csv", "confidential")), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var sent = Document("Person", source, path, "public");

        var peek = await _client.PostAsJsonAsync($"api/v1/ontologies/{saved.Id}/peek", new OntologySampleDto(sent, OntologyFormat.Yaml, "Person"), Ct);
        var samples = await _client.PostAsJsonAsync($"api/v1/ontologies/{saved.Id}/samples", new OntologySampleDto(sent, OntologyFormat.Yaml), Ct);
        var update = await _client.PutAsJsonAsync($"api/v1/ontologies/{saved.Id}", new OntologyInputDto("Staffing", null, OntologyFormat.Yaml, sent, saved.Version), Ct);

        Assert.Equal(HttpStatusCode.OK, peek.StatusCode);
        Assert.Equal(2, (await peek.Content.ReadFromJsonAsync<OntologyPeek>(JsonSerializerOptions.Web, Ct))!.Rows.Count);
        Assert.DoesNotContain("on leave", await peek.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, samples.StatusCode);
        Assert.Equal(2, Assert.Single((await samples.Content.ReadFromJsonAsync<OntologySampleReport>(JsonSerializerOptions.Web, Ct))!.Links).Matched);
        Assert.DoesNotContain("on leave", await samples.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        Assert.Contains("Person.remarks confidential → public", await update.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        static string Document(string thing, string source, string path, string label) => $$"""
            id: https://neurail.local/onto/staffing
            name: Staffing
            classes:
              {{thing}}:
                slots: [id, remarks]
                annotations: { neurail.source: '{{source}}', neurail.table: '{{path}}', neurail.status: confirmed }
              Visit:
                slots: [visit, who]
                annotations: { neurail.source: '$store:Files', neurail.table: visits.csv, neurail.status: confirmed }
            slots:
              id: { identifier: true, range: integer }
              remarks:
                annotations: { neurail.column: notes, neurail.sensitivity: {{label}} }
              visit: { range: integer }
              who:
                range: {{thing}}
                annotations: { neurail.column: staff }
            """;
    }

    [Fact]
    public async Task Peek_BadInput_Is400()
    {
        var (id, document) = await DraftAsync();

        var none = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto(document, OntologyFormat.Yaml), Ct);
        var unknown = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto(document, OntologyFormat.Yaml, "Nobody"), Ct);
        var broken = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/peek", new OntologySampleDto("classes: [", OntologyFormat.Yaml, "Customer"), Ct);
        var samples = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/samples", new OntologySampleDto(string.Empty, OntologyFormat.Yaml), Ct);

        await ProjectApiTests.AssertProblemAsync(none, "thing");
        await ProjectApiTests.AssertProblemAsync(unknown, "thing");
        await ProjectApiTests.AssertProblemAsync(broken, "document");
        await ProjectApiTests.AssertProblemAsync(samples, "document");
    }

    [Theory]
    [InlineData("samples")]
    [InlineData("peek")]
    [InlineData("interpret")]
    public async Task HelperEndpoint_OntologyOfAnotherWorkspace_Is404(string action)
    {
        var (id, document) = await DraftAsync();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = action == "interpret"
            ? await other.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto("call a b", "Helper"), Ct)
            : await other.PostAsJsonAsync($"api/v1/ontologies/{id}/{action}", new OntologySampleDto(document, OntologyFormat.Yaml, "Customer"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task HelperEndpoint_SignedOut_Is401()
    {
        var anonymous = _factory.CreateClient();

        var response = await anonymous.PostAsJsonAsync($"api/v1/ontologies/{Guid.NewGuid()}/samples", new OntologySampleDto("name: A", OntologyFormat.Yaml), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Interpret_WithAnAssistant_ReturnsTheModelsLinesTrimmed()
    {
        var (id, _) = await DraftAsync();
        await CreateHelperAsync();
        _model.ReplyWith("- call cust_mstr Customer\n`Customer has many Invoice`");

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto("the customer master is Customer", "Helper", ["Cust Mstr"]), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<OntologyInterpretResultDto>(Ct))!;
        Assert.Equal(["call cust_mstr Customer", "Customer has many Invoice"], result.Lines);
    }

    [Fact]
    public async Task Interpret_BadInput_Is400()
    {
        var (id, _) = await DraftAsync();

        var empty = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto(" ", "Helper"), Ct);
        var noAssistant = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto("call a b", " "), Ct);
        var unknown = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto("call a b", "Nobody"), Ct);
        var tooMany = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/interpret", new OntologyInterpretDto("call a b", "Helper", [.. Enumerable.Repeat("A", 101)]), Ct);

        await ProjectApiTests.AssertProblemAsync(empty, "text");
        await ProjectApiTests.AssertProblemAsync(noAssistant, "assistant");
        await ProjectApiTests.AssertProblemAsync(unknown, "assistant");
        await ProjectApiTests.AssertProblemAsync(tooMany, "things");
    }

    [Fact]
    public async Task Refresh_DocumentStoreWithAHelper_DraftsTheThingsTheModelNames()
    {
        var folder = Path.Join(_factory.DocumentsDirectory, "Notes");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Join(folder, "contract.txt"), "Contract C-1 for customer 1234567, renews 2027-03-01.", Ct);
        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Notes", null, DocumentStoreKind.Local, "Documents", "Notes", false, false, [".txt"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        await CreateHelperAsync();
        _model.ReplyWith("Contract: contract_id, renewal_date");
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Docs", null, OntologyFormat.Yaml, string.Empty), Ct);
        var id = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Id;

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/refresh-suggestions", new OntologyRefreshDto([new("$store:Notes", "contract.txt")], "Helper"), Ct);
        var tooLong = await _client.PostAsJsonAsync($"api/v1/ontologies/{id}/refresh-suggestions", new OntologyRefreshDto([new("$store:Notes")], new string('a', 201)), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var suggested = OntologySerializer.Read((await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Suggested!).Document!;
        Assert.Equal(["contract_id", "renewal_date"], suggested.Classes["Contract"].Slots);
        Assert.Contains(_model.Sent, messages => messages.Any(message => message.Text.Contains("[number]", StringComparison.Ordinal)));
        await ProjectApiTests.AssertProblemAsync(tooLong, "assistant");
    }

    [Fact]
    public async Task List_CountsWarnings()
    {
        var created = await _client.PostAsJsonAsync(
            "api/v1/ontologies", new OntologyInputDto("Twice", null, OntologyFormat.Yaml, "name: Twice\nclasses:\n  A:\n    slots: [b, b]\nslots:\n  b: {}\n"), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var page = (await _client.GetFromJsonAsync<OntologyPageDto>("api/v1/ontologies", Ct))!;

        var twice = Assert.Single(page.Items, item => item.Name == "Twice");
        Assert.Equal((0, 1), (twice.Errors, twice.Warnings));
    }

    // The M11.2c data: sales.db with 10 customers and 100 invoices, 97 of them to a known customer; refreshed into a draft.
    private async Task<(Guid Id, string Document)> DraftAsync()
    {
        var folder = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(folder);
        var file = Path.Join(folder, "sales.db");
        if (!File.Exists(file))
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA foreign_keys = OFF;
                CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, email TEXT);
                CREATE TABLE invoices (id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL REFERENCES customers(id), amount NUMERIC);
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 10)
                INSERT INTO customers SELECT i, 'Customer ' || i, 'c' || i || '@acme.test' FROM n;
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 100)
                INSERT INTO invoices SELECT i, CASE WHEN i <= 97 THEN (i % 10) + 1 ELSE 99 END, i * 10 FROM n;
                """;
            command.ExecuteNonQuery();
            var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".db"]), Ct);
            Assert.Equal(HttpStatusCode.Created, store.StatusCode);
            var database = new CredentialInputDto(
                "Sales", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "sales.db" }, new Dictionary<string, string?>());
            Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
        }

        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto($"Sales{Guid.NewGuid():N}"[..12], null, OntologyFormat.Yaml, string.Empty), Ct);
        var ontology = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var refreshed = await _client.PostAsJsonAsync($"api/v1/ontologies/{ontology.Id}/refresh-suggestions", new OntologyRefreshDto([new("Sales")]), Ct);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        return (ontology.Id, (await refreshed.Content.ReadFromJsonAsync<OntologyDto>(Ct))!.Document);
    }

    private async Task CreateHelperAsync()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantApiTests.Input("Helper"), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
