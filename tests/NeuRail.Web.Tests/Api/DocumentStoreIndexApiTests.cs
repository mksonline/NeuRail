using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Web.Client.Api;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using StoreSensitivity = NeuRail.Web.Client.Api.StoreSensitivity;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A store's search index (R2.1, R2.8) and the Chat tab's runs (R2.6): the index's model is chosen and checked, built
/// from the store's files, kept local for Confidential stores, and searched by Chat.
/// </summary>
public sealed class DocumentStoreIndexApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Contracts"));
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Contracts", "acme.md"), "# Acme\n\nThe Acme contract ends in 2027.", Ct);
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Contracts", "globex.md"), "# Globex\n\nGlobex cleans offices in Toronto.", Ct);
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Echo"), Ct);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Index_SetBuildRefreshAndRemove()
    {
        var store = await CreateStoreAsync("Contracts");

        var empty = await _client.GetFromJsonAsync<SearchIndexDto>(IndexPath(store), Ct);
        var set = await _client.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto("Echo", "hash"), Ct);
        var built = await BuildAsync(store);
        var refreshed = await BuildAsync(store);
        var removed = await _client.DeleteAsync(IndexPath(store), Ct);
        var after = await _client.GetFromJsonAsync<SearchIndexDto>(IndexPath(store), Ct);

        Assert.Equal(new SearchIndexDto(null, null, null, 0, 0), empty);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal((2, 2, 0, 2), (built.Files, built.Indexed, built.Unchanged, built.Index.Files));
        Assert.NotNull(built.Index.IndexedAt);
        Assert.Empty(built.Problems);
        Assert.Equal((2, 0, 2), (refreshed.Files, refreshed.Indexed, refreshed.Unchanged));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal((0, (DateTime?)null), (after!.Files, after.IndexedAt));
    }

    [Theory]
    [InlineData(null, "hash", "credential")]
    [InlineData("Missing", "hash", "credential")]
    [InlineData("Echo", "", "model")]
    public async Task Set_BadInput_Is400OnItsField(string? credential, string model, string field)
    {
        var store = await CreateStoreAsync("Contracts");

        var response = await _client.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto(credential, model), Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task Set_ConfidentialStoreWithAnExternalModel_Is400()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-not-real"), Ct);
        var store = await CreateStoreAsync("Contracts", StoreSensitivity.Confidential);

        var response = await _client.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto("Hosted", "text-embedding-3-small"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "credential");
    }

    [Fact]
    public async Task Update_ToConfidentialWhileTheIndexIsExternal_Is400()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-not-real"), Ct);
        var store = await CreateStoreAsync("Contracts");
        await _client.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto("Hosted", "text-embedding-3-small"), Ct);

        var response = await _client.PutAsJsonAsync($"api/v1/document-stores/{store.Id}", Input("Contracts", StoreSensitivity.Confidential), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "sensitivity");
    }

    [Fact]
    public async Task Build_WithoutAModel_Is400()
    {
        var store = await CreateStoreAsync("Contracts");

        var response = await _client.PostAsync(IndexPath(store) + "/build", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Index_OtherWorkspace_Is404()
    {
        var store = await CreateStoreAsync("Contracts");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var get = await other.GetAsync(IndexPath(store), Ct);
        var set = await other.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto("Echo", "hash"), Ct);
        var build = await other.PostAsync(IndexPath(store) + "/build", null, Ct);
        var remove = await other.DeleteAsync(IndexPath(store), Ct);

        Assert.All([get, set, build, remove], response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
    }

    [Fact]
    public async Task ChatRun_AsksTheIndexAndPublishesTheAnswer()
    {
        var store = await CreateStoreAsync("Contracts");
        await _client.PutAsJsonAsync(IndexPath(store), new SearchIndexInputDto("Echo", "hash"), Ct);
        await BuildAsync(store);
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Ask");

        var response = await _client.PostAsJsonAsync(
            RunPath(projectId), new RunRequestDto(ChatWorkflow, Chat: new ChatRequestDto("When does the Acme contract end?", [])), Ct);
        var events = await ReadAsync(response);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var published = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal(("chat", "answer"), (published.WidgetId, published.DataType));
        var answer = ((JsonElement)published.Value!).GetProperty("text").GetString();
        Assert.Contains("Contracts/acme.md", answer, StringComparison.Ordinal);
        Assert.Contains("When does the Acme contract end?", answer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(" ", 0, "chat.message")]
    [InlineData("Hi", ChatRequestDto.MaxTurns + 1, "chat.history")]
    public async Task ChatRun_BadMessageOrHistory_Is400(string message, int turns, string field)
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Ask");
        var history = Enumerable.Range(0, turns).Select(turn => new ChatTurn("q", "a")).ToList();

        var response = await _client.PostAsJsonAsync(RunPath(projectId), new RunRequestDto(ChatWorkflow, Chat: new ChatRequestDto(message, history)), Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    private static WorkflowDocument ChatWorkflow { get; } = ProjectSerializer.Read("""
        {
          "format": "flowchemy.project",
          "formatVersion": 1,
          "name": "Ask",
          "workflows": [
            {
              "id": "main",
              "name": "Main",
              "widgets": [
                { "id": "source", "type": "flowchemy.data-source", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "store": "$store:Contracts" } },
                { "id": "chat", "type": "flowchemy.chat", "version": 1, "position": { "x": 300, "y": 0 }, "properties": { "credential": "Echo", "model": "echo" } }
              ],
              "links": [ { "from": "source.knowledge", "to": "chat.knowledge" } ]
            }
          ]
        }
        """).Project!.Workflows[0];

    private static string IndexPath(DocumentStoreDto store) => $"api/v1/document-stores/{store.Id}/index";

    private static string RunPath(Guid projectId) => $"api/v1/projects/{projectId}/workflows/main/runs";

    private static DocumentStoreInputDto Input(string name, StoreSensitivity sensitivity = StoreSensitivity.Internal) =>
        new(name, null, DocumentStoreKind.Local, "Documents", "Contracts", false, false, null) { Sensitivity = sensitivity };

    private async Task<DocumentStoreDto> CreateStoreAsync(string name, StoreSensitivity sensitivity = StoreSensitivity.Internal)
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", Input(name, sensitivity), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
    }

    private async Task<IndexBuildDto> BuildAsync(DocumentStoreDto store)
    {
        var response = await _client.PostAsync(IndexPath(store) + "/build", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IndexBuildDto>(Ct))!;
    }

    private static async Task<List<RunEvent>> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
