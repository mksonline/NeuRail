using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>Saving what a person says about a table or file (R6.8, M20): what is kept, what is refused, and who may.</summary>
public sealed class SourceEditApiTests : IAsyncLifetime
{
    private const string Url = "api/v1/source-descriptions";

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string DataFolder => Path.Join(_factory.DocumentsDirectory, "Data");

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        Directory.CreateDirectory(DataFolder);
        await CreateDatabaseAsync("contact TEXT");
        await File.WriteAllTextAsync(Path.Join(DataFolder, "people.csv"), "name,contact\nAna,ana@example.com\nBo,bo@example.com\nCy,cy@example.com\n", Ct);
        await PostAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".csv", ".db"]));
        await PostAsync("api/v1/credentials", new CredentialInputDto(
            "hr-db", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>()));
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Save_ANameAndALoweredTag_KeepsBothAndAudits()
    {
        var opened = await OpenAsync();
        var saved = await SavedAsync(Input(opened, Lower(Describe(opened, "first_name", "Who it is"), "Email", "only test data")));

        Assert.Equal((1, 0), (saved.Objects[0].Version, opened.Objects[0].Version));
        var again = await OpenAsync();
        Assert.Equal(saved.Document, again.Document);
        Assert.Equal(opened.Document, again.Generated);
        var document = Read(again.Document);
        Assert.Equal("Who it is", document.SlotOf("Employee", "first_name")!.Description);
        Assert.Equal("internal", document.SlotOf("Employee", "Email")!.Annotation(OntologyAnnotations.Sensitivity));
        var events = await AuditAsync();
        Assert.Equal([(AuditEventTypes.SourceEdited, "hr-db: Employees"), (AuditEventTypes.OntologySensitivityLowered, "hr-db: Employees.Email confidential → internal (only test data)")], events);
    }

    [Fact]
    public async Task Save_AFile_KeepsItsEdits()
    {
        var opened = await OpenAsync(new("$store:Data", Path: "/people.csv"));

        await SavedAsync(Input(opened, Lower(Read(opened.Document), "contact", "made up"), "$store:Data"));

        Assert.Equal("internal", Read((await OpenAsync(new("$store:data", Path: "people.csv"))).Document).Slots["contact"].Annotation(OntologyAnnotations.Sensitivity));
    }

    [Fact]
    public async Task Save_AfterTheTypeChanged_AcceptsItAndMarksNoMore()
    {
        var opened = await OpenAsync();
        await SavedAsync(Input(opened, Lower(Read(opened.Document), "contact", "only test data")));
        await CreateDatabaseAsync("contact INTEGER");

        var changed = await OpenAsync();
        Assert.Equal(new ColumnMarkDto("contact", false, "text", "a whole number"), Assert.Single(changed.Objects[0].Marks!));
        Assert.Equal("internal", Read(changed.Document).Slots["contact"].Annotation(OntologyAnnotations.Sensitivity));

        var accepted = await SavedAsync(Input(changed, Read(changed.Document)));

        Assert.Empty(accepted.Objects[0].Marks!);
        Assert.Equal(changed.Document, accepted.Document);
        Assert.Empty((await OpenAsync()).Objects[0].Marks!);
    }

    [Fact]
    public async Task Save_NothingToSay_StoresAndAuditsNothing()
    {
        var opened = await OpenAsync();

        var saved = await SavedAsync(Input(opened, Read(opened.Document)));

        Assert.Equal(0, saved.Objects[0].Version);
        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task Save_LowerWithNoReason_Is400AndKeepsNothing()
    {
        var opened = await OpenAsync();
        var document = Describe(opened, "first_name", "Who it is");
        document = document with { Slots = document.Slots.SetItem("Email", document.Slots["Email"].WithAnnotation(OntologyAnnotations.Sensitivity, "public")) };

        Assert.Contains("Employee.Email", await RefusedAsync(Input(opened, document), "reason"), StringComparison.Ordinal);
        Assert.Equal(opened.Document, (await OpenAsync()).Document);
        Assert.Empty(await AuditAsync());
    }

    [Fact]
    public async Task Save_WhatASourceCantKeep_Is400AndKeepsNothing()
    {
        var opened = await OpenAsync();
        var document = Describe(opened, "first_name", "Who it is");
        document = document with { Slots = document.Slots.SetItem("Salary", document.Slots["Salary"] with { Range = "date" }) };

        Assert.Contains("Employee.Salary: its kind", await RefusedAsync(Input(opened, document), "document"), StringComparison.Ordinal);
        Assert.Equal(opened.Document, (await OpenAsync()).Document);
    }

    [Fact]
    public async Task Save_ASecret_Is400AndIsNotSentBack()
    {
        const string Secret = "sk-proj-AbCdEf0123456789AbCdEf0123456789";
        var opened = await OpenAsync();

        var said = await RefusedAsync(Input(opened, Describe(opened, "first_name", $"The key is {Secret}")), "document");

        Assert.Contains("FCH7109", said, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_OnAnOlderVersionOrAChangedTable_Is409()
    {
        var opened = await OpenAsync();
        await SavedAsync(Input(opened, Describe(opened, "first_name", "Who it is")));

        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(Input(opened, Describe(opened, "first_name", "Another")))).StatusCode);

        var latest = await OpenAsync();
        await CreateDatabaseAsync("phone_no TEXT");
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(Input(latest, Describe(latest, "first_name", "Another")))).StatusCode);
        Assert.Equal("Who it is", Read((await OpenAsync()).Document).Slots["first_name"].Description);
    }

    [Fact]
    public async Task Save_TwoAtOnce_OneWins()
    {
        var opened = await OpenAsync();

        var answers = await Task.WhenAll(Enumerable.Range(1, 4).Select(n => PutAsync(Input(opened, Describe(opened, "first_name", $"Text {n}")))));

        Assert.Equal(1, answers.Count(answer => answer.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(await AuditAsync());
    }

    [Theory]
    [InlineData("", 1, "source")]
    [InlineData("hr-db", 0, "objects")]
    [InlineData("hr-db", 21, "objects")]
    [InlineData("$store:Data", 2, "objects")]
    public async Task Save_BadShape_Is400(string source, int objects, string field) =>
        await RefusedAsync(new(source, "name: x", OntologyFormat.Yaml, [.. Enumerable.Range(1, objects).Select(n => new OpenedObjectDto($"t{n}", 0, "x"))]), field);

    [Fact]
    public async Task Save_TooLong_IsRefused()
    {
        var opened = await OpenAsync();

        await RefusedAsync(Input(opened, Read(opened.Document)) with { Document = new string('#', OntologyLimits.MaxBytes + 1) }, "document");
        Assert.Contains(
            (await PutAsync(Input(opened, Read(opened.Document)) with { Document = new string('#', (4 * OntologyLimits.MaxBytes) + 1) })).StatusCode,
            new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
    }

    [Fact]
    public async Task Save_NotSignedIn_Is401()
    {
        var input = Input(await OpenAsync(), OntologyDocument.Empty);
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(Url, input, Ct)).StatusCode);
    }

    [Fact]
    public async Task Save_AnotherWorkspacesSource_Is404AndItsEditsStayApart()
    {
        var opened = await OpenAsync();
        var file = await OpenAsync(new("$store:Data", Path: "people.csv"));
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(Url, Input(opened, Read(opened.Document)), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(Url, Input(file, Read(file.Document), "$store:Data"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Save_WithoutTheAntiforgeryToken_Is400()
    {
        var input = Input(await OpenAsync(), OntologyDocument.Empty);
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await PutAsync(input);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("antiforgery", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document!;

    private static OntologyDocument Describe(SourceDescriptionsDto opened, string detail, string text)
    {
        var document = Read(opened.Document);
        return document with { Slots = document.Slots.SetItem(detail, document.Slots[detail] with { Description = text }) };
    }

    private static OntologyDocument Lower(OntologyDocument document, string detail, string reason)
    {
        var slot = document.Slots[detail].WithAnnotation(OntologyAnnotations.Sensitivity, "internal");
        slot = slot with { Annotations = slot.Annotations.SetItem(OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(("from", OntologyValue.Of("confidential")), ("reason", OntologyValue.Of(reason))))) };
        return document with { Slots = document.Slots.SetItem(detail, slot) };
    }

    private static SourceDocumentInputDto Input(SourceDescriptionsDto opened, OntologyDocument document, string source = "hr-db") => new(
        source, OntologySerializer.Write(document, OntologyFormat.Yaml), OntologyFormat.Yaml, [.. opened.Objects.Select(each => new OpenedObjectDto(each.Name, each.Version, each.Described))]);

    private Task<HttpResponseMessage> PutAsync(SourceDocumentInputDto input) => _client.PutAsJsonAsync(Url, input, Ct);

    private async Task<SourceDescriptionsDto> SavedAsync(SourceDocumentInputDto input) => await DtoAsync(await PutAsync(input));

    private async Task<string> RefusedAsync(SourceDocumentInputDto input, string field)
    {
        var response = await PutAsync(input);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonSerializer.Deserialize<JsonElement>(answer).GetProperty("errors").GetProperty(field).ToString();
    }

    private async Task<SourceDescriptionsDto> OpenAsync(SourceDescriptionRequestDto? input = null) =>
        await DtoAsync(await _client.PostAsJsonAsync(Url, input ?? new("hr-db", "Employees"), Ct));

    private static async Task<SourceDescriptionsDto> DtoAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SourceDescriptionsDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<List<(string Type, string? Subject)>> AuditAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == AuditEventTypes.SourceEdited || row.Type == AuditEventTypes.OntologySensitivityLowered).OrderBy(row => row.Id).ToListAsync(Ct);
        return [.. rows.Select(row => (row.Type, row.Subject))];
    }

    private async Task PostAsync<T>(string url, T input)
    {
        var response = await _client.PostAsJsonAsync(url, input, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task CreateDatabaseAsync(string column)
    {
        SqliteConnection.ClearAllPools();
        var path = Path.Join(DataFolder, "hr.db");
        File.Delete(path);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, first_name TEXT, Email TEXT, Salary NUMERIC, {column});";
        await command.ExecuteNonQueryAsync(Ct);
    }
}
