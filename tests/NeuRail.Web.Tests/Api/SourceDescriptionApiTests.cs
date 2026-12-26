using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>What NeuRail knows by itself of a widget's source (R6.6, R6.7): what it answers, and who may ask.</summary>
public sealed class SourceDescriptionApiTests : IAsyncLifetime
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
        await CreateDatabaseAsync("""
            CREATE TABLE Teams (id INTEGER PRIMARY KEY, title TEXT NOT NULL);
            CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, Email TEXT, "Home Phone" TEXT, contact TEXT, team INTEGER REFERENCES Teams(id));
            INSERT INTO Employees VALUES (1, 'ana@example.com', '1', 'ana@example.com', NULL), (2, 'bo@example.com', '2', 'bo@example.com', NULL), (3, 'cy@example.com', '3', 'cy@example.com', NULL);
            """);
        await File.WriteAllTextAsync(Path.Join(DataFolder, "people.csv"), "name,contact\nAna,ana@example.com\nBo,bo@example.com\nCy,cy@example.com\n", Ct);
        await PostAsync("api/v1/document-stores", Store("Data"));
        await PostAsync("api/v1/credentials", Database("hr-db"));
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Open_ATable_IsOneThingWithItsKeyAndTagsByName()
    {
        var opened = await OpenAsync(new("hr-db", "employees"));

        var one = Assert.Single(opened.Objects);
        var document = OntologySerializer.Read(opened.Document, OntologyFormat.Yaml).Document!;
        Assert.Equal(("Employee", "hr-db", "Employees", false), (one.Thing, one.Source, one.Name, one.ValuesSeen));
        Assert.Equal("EmpID", document.IdentifierOf("Employee"));
        Assert.Equal(new Dictionary<string, SensitivityHintReason> { ["Email"] = SensitivityHintReason.Name, ["Home Phone"] = SensitivityHintReason.Name }, one.Tags);
        Assert.Null(one.Change);
    }

    [Fact]
    public async Task Open_AFile_LooksAtItsRowsAndSendsNone()
    {
        var response = await _client.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("$store:Data", Path: "/people.csv"), Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var one = Assert.Single(JsonSerializer.Deserialize<SourceDescriptionsDto>(text, JsonSerializerOptions.Web)!.Objects);

        Assert.True(one.ValuesSeen);
        Assert.Equal(SensitivityHintReason.Values, Assert.Single(one.Tags).Value);
        Assert.DoesNotContain("example.com", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_AfterTheSchemaChanged_SaysWhatChangedOnce()
    {
        await OpenAsync(new("hr-db", "Employees"));
        SqliteConnection.ClearAllPools();
        await CreateDatabaseAsync("CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, Email TEXT NOT NULL, contact TEXT, team INTEGER, Grade TEXT);");

        var changed = Assert.Single((await OpenAsync(new("hr-db", "Employees"))).Objects).Change;
        var again = Assert.Single((await OpenAsync(new("hr-db", "Employees"))).Objects).Change;

        Assert.Equal(["Grade"], changed!.Added);
        Assert.Equal(["Home Phone"], changed.Removed);
        Assert.Equal(["Email", "team"], changed.Changed);
        Assert.Null(again);
    }

    [Theory]
    [InlineData("SELECT e.contact, t.title FROM Employees e LEFT JOIN Teams t ON t.id = e.team WHERE e.contact = {{item}}", "Employees,Teams")]
    [InlineData("WITH q AS (SELECT * FROM main.teams) SELECT id FROM q", "Teams")]
    [InlineData("SELECT Teams FROM \"Employees\", (SELECT 1)", "Employees")]
    [InlineData("DELETE FROM Teams", "Teams")]
    public async Task Open_AQuery_ShowsTheTablesItNamesAndNeverRunsIt(string query, string names)
    {
        var opened = await OpenAsync(new("hr-db", Query: query));

        Assert.Equal(names, string.Join(',', opened.Objects.Select(each => each.Name)));
        Assert.All(opened.Objects, each => Assert.False(each.ValuesSeen));
        await using var scope = _factory.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().SourceDescriptions.IgnoreQueryFilters().ToListAsync(Ct);
        Assert.DoesNotContain(stored, row => row.Columns.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("hr-db", "Nothing", null, null, "no table or view named Nothing")]
    [InlineData("hr-db", null, "SELECT 1", null, "names no table")]
    [InlineData("hr-db", null, null, null, "Give the table")]
    [InlineData("hr-db", "Employees", "SELECT 1", null, "Give the table")]
    [InlineData("$store:Data", null, null, null, "Give one store")]
    [InlineData("$store:Data", null, null, "none.csv", "none.csv")]
    [InlineData("$store:Data", null, null, "hr.db", "CSV")]
    [InlineData("echo", "Employees", null, null, "isn't a database")]
    public async Task Open_WhatCantBeDescribed_Is400WithWhatToDo(string source, string? table, string? query, string? path, string says)
    {
        if (source == "echo")
        {
            // A row of another kind can only be one the move to the vault left behind (M35); the API makes no such row now.
            await using var scope = _factory.Services.CreateAsyncScope();
            var workspace = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.Where(user => user.Email == "ada@neurail.test").Select(user => user.WorkspaceId).SingleAsync(Ct);
            await _factory.ChangeInWorkspaceAsync(workspace, db =>
            {
                db.Credentials.Add(new Credential { Id = Guid.NewGuid(), Name = "echo", Kind = "echo" });
                return Task.CompletedTask;
            });
        }

        var response = await _client.PostAsJsonAsync(Url, new SourceDescriptionRequestDto(source, table, query, path), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(says, JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(Ct)).GetProperty("errors").ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_TheDatabaseFails_SaysNothingOfTheServer()
    {
        SqliteConnection.ClearAllPools();
        await File.WriteAllTextAsync(Path.Join(DataFolder, "hr.db"), new string('x', 5_000), Ct);

        var response = await _client.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("hr-db", "Employees"), Ct);

        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(Path.GetFileName(Path.TrimEndingDirectorySeparator(_factory.DataDirectory)), answer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_TooManyRequests_Is429()
    {
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3 };
        using var client = await factory.SignedInClientAsync("bo@example.com");
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("none", "Employees"), Ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task Open_TooLong_Is400()
    {
        foreach (var input in new SourceDescriptionRequestDto[]
        {
            new(new string('a', 600), "t"), new("hr-db", new string('a', 600)), new("hr-db", Query: "SELECT " + new string('a', 60_000)),
            new("$store:Data", Path: new string('a', 2_000) + ".csv"), new("$store:Data", Path: "a.xlsx", Sheet: new string('a', 600)),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(Url, input, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Open_NotSignedIn_Is401()
    {
        using var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("hr-db", "Employees"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Open_AnotherWorkspacesSource_Is404()
    {
        await OpenAsync(new("hr-db", "Employees"));
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("hr-db", "Employees"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("$store:Data", Path: "people.csv"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Open_WithoutTheAntiforgeryToken_Is400()
    {
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync(Url, new SourceDescriptionRequestDto("hr-db", "Employees"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("antiforgery", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_ACredentialOrAStore_DeletesItsDescriptions()
    {
        await OpenAsync(new("hr-db", "Employees"));
        await OpenAsync(new("$store:Data", Path: "people.csv"));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var credential = await db.Credentials.IgnoreQueryFilters().SingleAsync(row => row.Name == "hr-db", Ct);
        var store = await db.DocumentStores.IgnoreQueryFilters().SingleAsync(row => row.Name == "Data", Ct);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync(new Uri($"api/v1/credentials/{credential.Id}", UriKind.Relative), Ct)).StatusCode);
        var left = await db.SourceDescriptions.IgnoreQueryFilters().Select(row => row.Name).ToListAsync(Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync(new Uri($"api/v1/document-stores/{store.Id}", UriKind.Relative), Ct)).StatusCode);

        Assert.Equal(["people.csv"], left);
        Assert.Empty(await db.SourceDescriptions.IgnoreQueryFilters().ToListAsync(Ct));
    }

    [Fact]
    public async Task Rename_ACredentialOrAStore_TakesItsDescriptionsAlong()
    {
        await OpenAsync(new("hr-db", "Employees"));
        await OpenAsync(new("$store:Data", Path: "people.csv"));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var credential = await db.Credentials.IgnoreQueryFilters().SingleAsync(row => row.Name == "hr-db", Ct);
        var store = await db.DocumentStores.IgnoreQueryFilters().SingleAsync(row => row.Name == "Data", Ct);

        var credentialSaved = await _client.PutAsJsonAsync($"api/v1/credentials/{credential.Id}", Database("staff"), Ct);
        var storeSaved = await _client.PutAsJsonAsync($"api/v1/document-stores/{store.Id}", Store("Files"), Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (credentialSaved.StatusCode, storeSaved.StatusCode));
        Assert.Equal(["$store:Files", "staff"], await db.SourceDescriptions.IgnoreQueryFilters().Select(row => row.SourceName).Order().ToListAsync(Ct));
    }

    private static CredentialInputDto Database(string name) =>
        new(name, "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "hr.db" }, new Dictionary<string, string?>());

    private static DocumentStoreInputDto Store(string name) => new(name, null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".csv", ".db"]);

    private async Task<SourceDescriptionsDto> OpenAsync(SourceDescriptionRequestDto input)
    {
        var response = await _client.PostAsJsonAsync(Url, input, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SourceDescriptionsDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task PostAsync<T>(string url, T input)
    {
        var response = await _client.PostAsJsonAsync(url, input, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task CreateDatabaseAsync(string sql)
    {
        var path = Path.Join(DataFolder, "hr.db");
        File.Delete(path);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }
}
