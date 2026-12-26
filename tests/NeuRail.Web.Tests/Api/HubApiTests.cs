using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using static NeuRail.Web.Tests.Api.WorkflowNodes;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Sensitivity = NeuRail.Core.Data.Sensitivity;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The Hub and the Conversation through the server (R10.9 to R10.13, DEC-173): a Chat tab message runs only the
/// Conversation's side and is answered in the tab; Use this passes the chosen answer on without a model; and the rules
/// that follow a widget's agent follow the one an Agent card links to a Hub.
/// </summary>
public sealed class HubApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        (await AssistantSeeds.EchoAsync(_client, "Local", Ct)).EnsureSuccessStatusCode();
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Talk");
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, NeuRailAppFactory.Agent("Analyst", "Local", "echo"));
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Chat_AMessage_IsAnsweredInTheTabAndRunsOnlyTheConversationsSide()
    {
        var events = await RunAsync(Talk(), new ChatRequestDto("What is new?", []));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Equal(["card", "hub", "chat"], events.OfType<WidgetStarted>().Select(step => step.WidgetId));
        var published = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal(("chat", "answer"), (published.WidgetId, published.DataType));
        Assert.Contains("What is new?", ((JsonElement)published.Value!).GetProperty("text").GetString(), StringComparison.Ordinal);

        // The answer stays in the tab: the Conversation's output carries nothing on.
        Assert.Empty(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "chat").Outputs);
    }

    [Fact]
    public async Task Chat_UseThis_PassesTheChosenAnswerOnAndAsksNoModel()
    {
        var events = await RunAsync(Talk(), new ChatRequestDto("What is new?", []) { UseThis = new Answer("The chosen answer.", []) });

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var steps = events.OfType<WidgetSucceeded>().ToList();
        Assert.Equal("Report: The chosen answer.", steps.Single(step => step.WidgetId == "after").Outputs.Single().Text);

        // Nothing was asked: no step used a model, and no text of the run came from one.
        Assert.All(steps, step => Assert.Null(step.Usage));
        Assert.DoesNotContain(steps.SelectMany(step => step.Outputs), output => output.Text.Contains("ECHO", StringComparison.Ordinal));
        Assert.DoesNotContain(events.OfType<ResultPublished>(), result => result.WidgetId == "chat");
    }

    [Fact]
    public async Task Chat_UseThisWithMemoryOn_RemembersNoTurn()
    {
        var remember = await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(RememberChats: true), Ct);
        remember.EnsureSuccessStatusCode();
        var conversation = Guid.NewGuid();

        await RunAsync(Talk(), new ChatRequestDto("What is new?", [], conversation) { UseThis = new Answer("The chosen answer.", []) });
        Assert.Empty((await _client.GetFromJsonAsync<List<ConversationSummaryDto>>("api/v1/conversations", Ct))!);

        // The same message without a chosen answer is a turn, and is remembered.
        await RunAsync(Talk(), new ChatRequestDto("What is new?", [], conversation));
        Assert.Single((await _client.GetFromJsonAsync<List<ConversationSummaryDto>>("api/v1/conversations", Ct))!);
    }

    [Theory]
    [InlineData(ChatRequestDto.MaxAnswerLength + 1, 0, 10)]
    [InlineData(0, 0, 10)]
    [InlineData(10, ChatRequestDto.MaxCitations + 1, 10)]
    [InlineData(10, 1, ChatRequestDto.MaxPassageLength + 1)]
    public async Task Chat_UseThisOverItsLimits_Is400AtItsFieldAndRunsNothing(int length, int citations, int passage)
    {
        var chosen = new Answer(new string('a', length), [.. Enumerable.Range(1, citations).Select(number => new Citation(number, "Store", "file.md", null, new string('p', passage)))]);

        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Talk(), Chat: new ChatRequestDto("What is new?", []) { UseThis = chosen }), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "chat.useThis");
    }

    [Theory]
    [InlineData("Sto\u0007re", "file.md", null)]
    [InlineData("Store", "file\n.md", null)]
    [InlineData("Store", "file.md", "Page\r3")]
    public async Task Chat_UseThisWithAControlCharacterInASourcesName_Is400AtItsField(string store, string path, string? location)
    {
        var chosen = new Answer("The chosen answer [1].", [new Citation(1, store, path, location, "A passage.")]);

        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Talk(), Chat: new ChatRequestDto("What is new?", []) { UseThis = chosen }), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "chat.useThis");
    }

    [Fact]
    public async Task Chat_UseThisOnAConversationWithoutAHub_IsNeverAnsweredFromAnEarlierRunsChoice()
    {
        // No step key holds what the Chat tab sends: a Conversation kept in the step cache would give the first run's
        // chosen answer to the second.
        var talk = Talk();
        var alone = talk with { Widgets = [.. talk.Widgets.Where(node => node.Id is "chat" or "after")], Links = [new Link("chat.answer", "after.input")] };

        await RunAsync(alone, new ChatRequestDto("What is new?", []) { UseThis = new Answer("The first choice.", []) });
        var second = await RunAsync(alone, new ChatRequestDto("What is new?", []) { UseThis = new Answer("The second choice.", []) });

        var steps = second.OfType<WidgetSucceeded>().ToList();
        Assert.False(steps.Single(step => step.WidgetId == "chat").FromCache);
        Assert.Equal("Report: The second choice.", steps.Single(step => step.WidgetId == "after").Outputs.Single().Text);
    }

    [Fact]
    public async Task Chat_UseThisSignedOutOrInAnotherWorkspace_Is401And404()
    {
        var request = new RunRequestDto(Talk(), Chat: new ChatRequestDto("What is new?", []) { UseThis = new Answer("The chosen answer.", []) });
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().PostAsJsonAsync(RunPath(), request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(RunPath(), request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Chat_AMessageWithAQuestionLinked_RunsTheWholeWorkflow()
    {
        // A Conversation that takes its question from a link isn't the tab's: the message picks no side.
        var talk = Talk();
        var workflow = talk with { Links = [.. talk.Links, new Link("in.text", "chat.question")] };

        var events = await RunAsync(workflow, new ChatRequestDto("What is new?", []));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Contains(events.OfType<WidgetStarted>(), step => step.WidgetId == "other");
        Assert.StartsWith("Report: ", events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "after").Outputs.Single().Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("hub.hub", "chat.hub", "Conversation would send")]
    [InlineData("in.text", "hub.brief", "Hub would send")]
    public async Task CheckAndRun_ConfidentialKnowledgeToAHostedAgentThroughAHub_StopWithFch5009AtTheCard(string from, string to, string asks)
    {
        // The agent is named on the card and works where the Hub's knowledge is read: at the Conversation, or at a Hub
        // that answers its Brief by itself. Either way the rule finds it by its link.
        var store = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("Secret", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Confidential), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AssistantSeeds.OpenAiAsync(_client, "Hosted", "sk-test-0000", Ct)).StatusCode);
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, NeuRailAppFactory.Agent("Analyst", "Hosted"));
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                Node("card", "flowchemy.agent", new JsonObject { ["agent"] = "Analyst" }, version: 2),
                Node("hub", "flowchemy.hub"),
                Node("chat", "flowchemy.chat", version: 3),
                Start("Summarize."),
                Node("source", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" }),
            ],
            Links = [new Link("card.out", "hub.agent"), new Link("source.knowledge", "hub.knowledge"), new Link(from, to)],
        };

        var check = await _client.PostAsJsonAsync(Path("check"), new CheckRequestDto(workflow), Ct);
        var issue = Assert.Single((await check.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!.Issues, each => each.Code == IssueCodes.ConfidentialToExternal);
        var events = await RunAsync(workflow, null);

        Assert.Equal((IssueSeverity.Error, "widgets[0].properties.agent", "card"), (issue.Severity, issue.Path, issue.Target?.WidgetId));
        Assert.StartsWith(asks, issue.Message, StringComparison.Ordinal);
        Assert.Contains("the agent \"Analyst\"", issue.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(events, each => each is WidgetStarted);
        Assert.Contains(Assert.IsType<RunCompleted>(events[^1]).Issues, each => each.Code == IssueCodes.ConfidentialToExternal);
    }

    [Fact]
    public async Task Check_AConversationOnAHub_EstimatesOneCallWhereTheAgentWorks()
    {
        // The Hub only passes on what is linked; the Conversation asks its agent once.
        var response = await _client.PostAsJsonAsync(Path("check"), new CheckRequestDto(Talk()), Ct);

        var result = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
        Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(1, result.Estimate.ModelCalls);
    }

    [Fact]
    public async Task Run_AHubWithoutAnAgent_FailsAtTheHubAndSaysWhatToLink()
    {
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Start("Summarize."), Node("hub", "flowchemy.hub")],
            Links = [new Link("in.text", "hub.brief")],
        };

        var events = await RunAsync(workflow, null);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal("hub", failed.WidgetId);
        Assert.Contains("The Hub has no agent to do this.", failed.Message, StringComparison.Ordinal);
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    private static WidgetNode Start(string text) =>
        Node("in", "flowchemy.start", new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Text", ["value"] = text }) }, version: 2);

    // An Agent card into a Hub, a Conversation on it and a Brief after that; beside them, Variables into another Brief.
    private static WorkflowDocument Talk() => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("card", "flowchemy.agent", new JsonObject { ["agent"] = "Analyst" }, version: 2),
            Node("hub", "flowchemy.hub"),
            Node("chat", "flowchemy.chat", version: 3),
            Node("after", "flowchemy.brief", new JsonObject { ["brief"] = "Report: {input}" }, version: 2),
            Start("Hi"),
            Node("other", "flowchemy.brief", new JsonObject { ["brief"] = "Elsewhere: {input}" }, version: 2),
        ],
        Links = [new Link("card.out", "hub.agent"), new Link("hub.hub", "chat.hub"), new Link("chat.answer", "after.input"), new Link("in.text", "other.input")],
    };

    private string Path(string what) => $"api/v1/projects/{_projectId}/workflows/main/{what}";

    private string RunPath() => Path("runs");

    private async Task<List<RunEvent>> RunAsync(WorkflowDocument workflow, ChatRequestDto? chat)
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(workflow, Chat: chat), Ct);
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
