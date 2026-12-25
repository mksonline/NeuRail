using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// An ontology that states a label below Confidential for a column whose values looked personal (R7.14, DEC-147): a new one,
/// an import and a save ask why, audit it and warn. An ontology that stated it before keeps working.
/// </summary>
public sealed class PersonalLabelApiTests : IAsyncLifetime
{
    private const string Said = "People: Person.contact confidential → internal, though its values looked personal";

    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Join(folder, "people.csv"), "name,contact\nAna,ana@example.com\nBo,bo@example.com\nCy,cy@example.com\n", Ct);
        await OkAsync(await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", true, false, [".csv"]), Ct));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task CreateAndImport_LowForAPersonalColumn_AskWhyThenAudit()
    {
        await FindPersonalAsync();

        var refused = await ReasonAsync(await CreateAsync(People("internal")));
        Assert.Contains("Person.contact confidential → internal, though its values looked personal", refused, StringComparison.Ordinal);
        await ReasonAsync(await ImportAsync(null));
        Assert.Empty(await AuditAsync());

        await OkAsync(await CreateAsync(People("internal"), "made-up people"));
        await OkAsync(await ImportAsync("only test data", "Imported"));

        Assert.Equal([$"{Said} (made-up people)", $"{Said} (only test data)".Replace("People:", "Imported:", StringComparison.Ordinal)], await AuditAsync());
    }

    [Fact]
    public async Task Create_ReasonInTheDocument_IsEnough()
    {
        await FindPersonalAsync();

        await OkAsync(await CreateAsync(People("internal", "      neurail.sensitivity_override: { from: confidential, reason: demo data }")));

        Assert.Equal([$"{Said} (demo data)"], await AuditAsync());
        Assert.DoesNotContain(await CheckAsync(People("internal", "      neurail.sensitivity_override: { from: confidential, reason: demo data }")), issue => issue.Message.Contains("looked personal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Save_NewlyStatedLow_AsksWhyAndAudits()
    {
        await FindPersonalAsync();
        var made = await MadeAsync(await CreateAsync(People(null)));

        await ReasonAsync(await SaveAsync(made, People("public")));
        await OkAsync(await SaveAsync(made, People("public"), "made-up people"));

        Assert.Equal([$"{Said} (made-up people)".Replace("internal", "public", StringComparison.Ordinal)], await AuditAsync());
    }

    [Fact]
    public async Task Save_StatedLowBeforeTheValuesWereSeen_IsNotAskedAgainAndWarns()
    {
        // An ontology of before: what it shows doesn't change and a save of something else goes through.
        var made = await MadeAsync(await CreateAsync(People("internal")));
        Assert.DoesNotContain(await CheckAsync(People("internal")), issue => issue.Code == IssueCodes.SensitivityLowered);

        await FindPersonalAsync();
        await OkAsync(await SaveAsync(made, People("internal").Replace("Person:", "Person:\n    description: Someone", StringComparison.Ordinal)));

        Assert.Empty(await AuditAsync());
        var warning = Assert.Single(await CheckAsync(People("internal")), issue => issue.Code == IssueCodes.SensitivityLowered);
        Assert.Equal(
            (IssueSeverity.Warning, "slots.contact.annotations.neurail.sensitivity", "Person.contact is labelled internal, but its values looked personal in an earlier read."),
            (warning.Severity, warning.Path, warning.Message));
    }

    [Theory]
    [InlineData("confidential")]
    [InlineData(null)]
    public async Task Create_NothingShown_AsksNothing(string? label)
    {
        await FindPersonalAsync();

        await OkAsync(await CreateAsync(People(label)));

        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task Create_LoweredOnTheSourceWithAReason_IsNotAskedAgain()
    {
        var opened = await FindPersonalAsync();
        var document = OntologySerializer.Read(opened.Document, OntologyFormat.Yaml).Document!;
        var slot = document.Slots["contact"].WithAnnotation(OntologyAnnotations.Sensitivity, "internal");
        slot = slot with { Annotations = slot.Annotations.SetItem(OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(("from", OntologyValue.Of("confidential")), ("reason", OntologyValue.Of("made up"))))) };
        await OkAsync(await _client.PutAsJsonAsync(
            "api/v1/source-descriptions",
            new SourceDocumentInputDto("$store:Data", OntologySerializer.Write(document with { Slots = document.Slots.SetItem("contact", slot) }, OntologyFormat.Yaml), OntologyFormat.Yaml, [.. opened.Objects.Select(each => new OpenedObjectDto(each.Name, each.Version, each.Described))]),
            Ct));

        await OkAsync(await CreateAsync(People("internal")));
    }

    [Fact]
    public async Task Create_AFileNamedAfterAPerson_AsksForTheNameWithItsEndingToo()
    {
        var photos = Path.Join(_factory.DocumentsDirectory, "Data", "photos");
        Directory.CreateDirectory(photos);
        foreach (var id in new[] { "123-45-6789", "234-56-7890", "345-67-8901" })
        {
            await File.WriteAllTextAsync(Path.Join(photos, id + ".csv"), "a\n1\n", Ct);
        }

        await OkAsync(await _client.PostAsJsonAsync("api/v1/source-descriptions", new SourceDescriptionRequestDto("$store:Data", Path: "photos/"), Ct));
        var document = string.Join('\n', "name: People", "classes:", "  Photo:", "    annotations:", "      neurail.source: $store:Data", "      neurail.table: photos/", "    slots: [file]",
            "slots:", "  file:", "    annotations:", "      neurail.column: file", "      neurail.sensitivity: internal");

        Assert.Contains("Photo.file confidential → internal, though its values looked personal", await ReasonAsync(await CreateAsync(document)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_AnotherDetailsReason_DoesNotSpeakForThisOne()
    {
        await FindPersonalAsync();
        var document = string.Join('\n', "name: People", "classes:", "  Person:", "    annotations:", "      neurail.source: $store:Data", "      neurail.table: people.csv", "    slots: [contact, reach]",
            "slots:", "  contact:", "    annotations:", "      neurail.column: contact", "      neurail.sensitivity: internal",
            "  reach:", "    annotations:", "      neurail.column: contact", "      neurail.sensitivity: internal", "      neurail.sensitivity_override: { from: confidential, reason: demo data }");

        Assert.Contains("Person.contact", await ReasonAsync(await CreateAsync(document)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_ALongReason_IsKeptWhole()
    {
        await FindPersonalAsync();
        var reason = new string('r', 195) + " end.";

        await OkAsync(await CreateAsync(People("internal"), reason));

        var subject = Assert.Single(await AuditAsync())!;
        Assert.StartsWith("People: Person.contact confidential", subject, StringComparison.Ordinal);
        Assert.EndsWith($"… ({reason})", subject, StringComparison.Ordinal);
        Assert.Equal(AuditEvent.MaxSubjectLength, subject.Length);
    }

    [Fact]
    public async Task Create_AnotherWorkspacesTags_SayNothing()
    {
        await FindPersonalAsync();
        var other = await _factory.SignedInClientAsync("bo@neurail.test");

        await OkAsync(await other.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, People("internal")), Ct));
    }

    private static string People(string? label, string more = "") => string.Join('\n', [
        "name: People", "classes:", "  Person:", "    annotations:", "      neurail.source: $store:Data", "      neurail.table: people.csv", "    slots: [name, contact]",
        "slots:", "  name: {}", "  contact:", "    annotations:", "      neurail.column: contact",
        .. label is null ? Array.Empty<string>() : [$"      neurail.sensitivity: {label}"], more]);

    // The Ontology button's look at the file, which tags what its values look like.
    private async Task<SourceDescriptionsDto> FindPersonalAsync()
    {
        var response = await _client.PostAsJsonAsync("api/v1/source-descriptions", new SourceDescriptionRequestDto("$store:Data", Path: "people.csv"), Ct);
        await OkAsync(response);
        return (await response.Content.ReadFromJsonAsync<SourceDescriptionsDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private Task<HttpResponseMessage> CreateAsync(string document, string? reason = null) =>
        _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, document, Reason: reason), Ct);

    private Task<HttpResponseMessage> ImportAsync(string? reason, string name = "People") =>
        _client.PostAsJsonAsync("api/v1/ontologies/import", new OntologyImportDto("people.yaml", People("internal"), name, reason), Ct);

    private Task<HttpResponseMessage> SaveAsync(OntologyDto made, string document, string? reason = null) =>
        _client.PutAsJsonAsync($"api/v1/ontologies/{made.Id}", new OntologyInputDto(made.Name, null, OntologyFormat.Yaml, document, made.Version, reason), Ct);

    private async Task<List<ValidationIssue>> CheckAsync(string document)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies/check", new OntologyCheckDto(document, OntologyFormat.Yaml), Ct);
        await OkAsync(response);
        return [.. (await response.Content.ReadFromJsonAsync<OntologyCheckResultDto>(JsonSerializerOptions.Web, Ct))!.Issues.Select(each => each.Issue)];
    }

    private static async Task<OntologyDto> MadeAsync(HttpResponseMessage response)
    {
        await OkAsync(response);
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private static async Task<string> ReasonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(Ct)).GetProperty("errors").GetProperty("reason")[0].GetString()!;
    }

    private static async Task OkAsync(HttpResponseMessage response) => Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));

    private async Task<List<string?>> AuditAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == AuditEventTypes.OntologySensitivityLowered).OrderBy(row => row.Id).Select(row => row.Subject).ToListAsync(Ct);
    }
}
