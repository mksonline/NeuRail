using System.Net;
using System.Net.Http.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>Memory (R2.7, P12): Chat tab turns remembered only while Memory is on, each user's own, and deletable.</summary>
public sealed class ConversationApiTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Echo"), Ct);
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Contracts"));
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Contracts", "acme.md"), "# Acme\n\nThe Acme contract ends in 2027.", Ct);
        var created = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("Contracts", null, DocumentStoreKind.Local, "Documents", "Contracts", false, false, null), Ct);
        var store = (await created.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
        await _client.PutAsJsonAsync($"api/v1/document-stores/{store.Id}/index", new SearchIndexInputDto("Echo", "hash"), Ct);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"api/v1/document-stores/{store.Id}/index/build", null, Ct)).StatusCode);
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Ask");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Chat_MemoryOff_RemembersNothing()
    {
        await ChatAsync(_client, Guid.NewGuid(), "What's new?");

        Assert.Empty(await ListAsync(_client));
        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    public async Task Chat_MemoryOn_RemembersEachAnsweredTurn()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();

        await ChatAsync(_client, id, "What's new?");
        await ChatAsync(_client, id, "And then?");
        var list = await ListAsync(_client);
        var conversation = await _client.GetFromJsonAsync<ConversationDto>($"api/v1/conversations/{id}", Ct);

        var summary = Assert.Single(list);
        Assert.Equal((id, _projectId, "Ask", "What's new?", 2), (summary.Id, summary.ProjectId, summary.ProjectName, summary.Title, summary.TurnCount));
        Assert.Equal(["What's new?", "And then?"], conversation!.Turns.Select(turn => turn.Question));
        Assert.All(conversation.Turns, turn => Assert.Equal("chat", turn.WidgetId));
        Assert.False(string.IsNullOrEmpty(conversation.Turns[0].Answer.Text));
    }

    [Fact]
    public async Task Chat_MemoryTurnedOff_StopsRemembering()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();
        await ChatAsync(_client, id, "What's new?");
        await RememberAsync(_client, false);

        await ChatAsync(_client, id, "And then?");

        Assert.Equal(1, Assert.Single(await ListAsync(_client)).TurnCount);
    }

    [Fact]
    public async Task List_ForAProject_ShowsOnlyItsChats()
    {
        await RememberAsync(_client, true);
        var other = await NeuRailAppFactory.CreateProjectAsync(_client, "Other");
        await ChatAsync(_client, Guid.NewGuid(), "Here?");
        await ChatAsync(_client, Guid.NewGuid(), "There?", other);

        var list = await _client.GetFromJsonAsync<List<ConversationSummaryDto>>($"api/v1/conversations?projectId={other}", Ct);

        Assert.Equal("There?", Assert.Single(list!).Title);
    }

    [Fact]
    public async Task Conversation_OfAnotherUserInTheWorkspace_Is404UnlistedAndUntouched()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();
        await ChatAsync(_client, id, "Mine?");
        var grace = await SameWorkspaceClientAsync("grace@neurail.test");
        await RememberAsync(grace, true);

        await ChatAsync(grace, id, "Can I add to it?");
        var list = await ListAsync(grace);
        var get = await grace.GetAsync($"api/v1/conversations/{id}", Ct);
        var delete = await grace.DeleteAsync($"api/v1/conversations/{id}", Ct);
        var deleteAll = await grace.DeleteAsync("api/v1/conversations", Ct);

        Assert.Empty(list);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NoContent), (get.StatusCode, delete.StatusCode, deleteAll.StatusCode));
        Assert.Equal(1, Assert.Single(await ListAsync(_client)).TurnCount);
    }

    [Fact]
    public async Task Conversation_OfAnotherWorkspace_Is404AndUnlisted()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();
        await ChatAsync(_client, id, "Mine?");
        var bob = await _factory.SignedInClientAsync("bob@neurail.test");

        var list = await ListAsync(bob);
        var get = await bob.GetAsync($"api/v1/conversations/{id}", Ct);
        var delete = await bob.DeleteAsync($"api/v1/conversations/{id}", Ct);

        Assert.Empty(list);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (get.StatusCode, delete.StatusCode));
        Assert.Single(await ListAsync(_client));
    }

    [Fact]
    public async Task Delete_RemovesItAndWritesAnAuditEntryWithTheTitle()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();
        await ChatAsync(_client, id, "What's new?");
        await ChatAsync(_client, Guid.NewGuid(), "Keep me");

        var response = await _client.DeleteAsync($"api/v1/conversations/{id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Keep me", Assert.Single(await ListAsync(_client)).Title);
        Assert.Equal(["What's new?"], await AuditSubjectsAsync(AuditEventTypes.ConversationDeleted));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/conversations/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task DeleteAll_RemovesTheUsersChatsAndWritesAnAuditEntryWithTheCount()
    {
        await RememberAsync(_client, true);
        await ChatAsync(_client, Guid.NewGuid(), "One");
        await ChatAsync(_client, Guid.NewGuid(), "Two");

        var response = await _client.DeleteAsync("api/v1/conversations", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await ListAsync(_client));
        Assert.Equal(["2"], await AuditSubjectsAsync(AuditEventTypes.ConversationsDeleted));
    }

    [Fact]
    public async Task DeleteProject_DeletesItsChats()
    {
        await RememberAsync(_client, true);
        await ChatAsync(_client, Guid.NewGuid(), "What's new?");

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/projects/{_projectId}", Ct)).StatusCode);

        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    public async Task Chat_ConversationAtItsTurnLimit_DropsTheOldestTurn()
    {
        await RememberAsync(_client, true);
        var id = Guid.NewGuid();
        var turns = Enumerable.Range(1, Conversation.MaxTurns)
            .Select(number => new RememberedTurnDto($"Q{number}", "chat", new Answer($"A{number}", []), DateTime.UnixEpoch))
            .ToList();
        await SeedAsync(id, "Q1", DateTime.UnixEpoch, turns);

        await ChatAsync(_client, id, "Newest");
        var conversation = await _client.GetFromJsonAsync<ConversationDto>($"api/v1/conversations/{id}", Ct);

        Assert.Equal(Conversation.MaxTurns, conversation!.Turns.Count);
        Assert.Equal(("Q2", "Newest"), (conversation.Turns[0].Question, conversation.Turns[^1].Question));
    }

    [Fact]
    public async Task Chat_UserAtTheChatLimit_DropsTheLeastRecentChat()
    {
        await RememberAsync(_client, true);
        for (var number = 0; number < Conversation.MaxPerUser; number++)
        {
            await SeedAsync(Guid.NewGuid(), $"Old {number}", DateTime.UnixEpoch.AddMinutes(number), []);
        }

        await ChatAsync(_client, Guid.NewGuid(), "Newest");
        var titles = (await ListAsync(_client)).Select(summary => summary.Title).ToList();

        Assert.Equal(Conversation.MaxPerUser, titles.Count);
        Assert.Equal("Newest", titles[0]);
        Assert.DoesNotContain("Old 0", titles);
        Assert.Contains("Old 1", titles);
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

    private async Task ChatAsync(HttpClient client, Guid conversationId, string message, Guid? projectId = null)
    {
        var response = await client.PostAsJsonAsync(
            $"api/v1/projects/{projectId ?? _projectId}/workflows/main/runs",
            new RunRequestDto(ChatWorkflow, Chat: new ChatRequestDto(message, [], conversationId)),
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The turn is remembered once the stream ends.
        Assert.Contains("\"type\":\"resultPublished\"", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task RememberAsync(HttpClient client, bool on)
    {
        var response = await client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(RememberChats: on), Ct);
        Assert.Equal(on, (await response.Content.ReadFromJsonAsync<PreferencesDto>(Ct))!.RememberChats);
    }

    private static async Task<List<ConversationSummaryDto>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<ConversationSummaryDto>>("api/v1/conversations", Ct))!;

    // Another account in Ada's workspace, as a workspace's second member would be.
    private async Task<HttpClient> SameWorkspaceClientAsync(string email)
    {
        var user = await _factory.AddUserAsync(email, Password);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            var workspace = await db.Users.Where(row => row.Email == "ada@neurail.test").Select(row => row.WorkspaceId).SingleAsync(Ct);
            await db.Users.Where(row => row.Id == user.Id).ExecuteUpdateAsync(setters => setters.SetProperty(row => row.WorkspaceId, workspace), Ct);
        }

        return await _factory.SignInAsync(email, Password);
    }

    private async Task SeedAsync(Guid id, string title, DateTime updatedAt, List<RememberedTurnDto> turns)
    {
        NeuRailUser ada;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            ada = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.SingleAsync(row => row.Email == "ada@neurail.test", Ct);
        }

        await _factory.ChangeInWorkspaceAsync(ada.WorkspaceId, db =>
        {
            db.Conversations.Add(new Conversation
            {
                Id = id,
                ProjectId = _projectId,
                UserId = ada.Id,
                Title = title,
                CreatedAt = updatedAt,
                UpdatedAt = updatedAt,
                TurnCount = turns.Count,
                Turns = System.Text.Json.JsonSerializer.Serialize(turns, System.Text.Json.JsonSerializerOptions.Web),
            });
            return Task.CompletedTask;
        });
    }

    private async Task<int> CountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Conversations.IgnoreQueryFilters().CountAsync(Ct);
    }

    private async Task<List<string?>> AuditSubjectsAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(row => row.Type == type).Select(row => row.Subject).ToListAsync(Ct);
    }
}
