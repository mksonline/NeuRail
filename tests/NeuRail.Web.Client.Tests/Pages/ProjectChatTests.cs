using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The run panel's Chat tab (R2.6): each message is a run with the conversation so far; answers show their sources.</summary>
public sealed class ProjectChatTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectChatTests()
    {
        _project = Api.AddProject("Ask");
        Api.Widgets.AddRange([TestWidgets.DataSource, TestWidgets.Chat]);
        Api.Workflows[_project.Id] = (1, ChatWorkflow(questionLinked: false));
        Answer("Acme ends in 2027 [1].", new Citation(1, "Contracts", "acme.pdf", "Page 3", "The Acme contract ends in 2027."));
    }

    [Fact]
    public void Send_Message_RunsWithItAndShowsTheAnswerWithItsSources()
    {
        var cut = OpenChat();

        Send(cut, "Which contracts end in 2027?");

        // Wait for the run to finish, not only for the answer, so a last render doesn't replace the button clicked below.
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Acme ends in 2027 [1].", cut.Find("#chat-turns").TextContent, StringComparison.Ordinal);
            Assert.Empty(cut.FindAll("#chat-thinking"));
        });
        var request = Assert.Single(Api.RunRequests);
        Assert.Equal(("Which contracts end in 2027?", 0, null), (request.Chat!.Message, request.Chat.History.Count, request.TargetWidgetId));
        Assert.Equal("[1] Contracts/acme.pdf, Page 3", cut.Find(".citation button").TextContent.Trim());
        cut.On(".citation button", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("The Acme contract ends in 2027.", cut.Find(".passage").TextContent));
    }

    [Fact]
    public void Send_FollowUp_CarriesTheEarlierTurns()
    {
        var cut = OpenChat();
        Send(cut, "Which contracts end in 2027?");
        cut.WaitForAssertion(() =>
        {
            Assert.Single(cut.FindAll(".chat-answer"));
            Assert.Empty(cut.FindAll("#chat-thinking"));
        });

        Send(cut, "and their values?");

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".chat-answer").Count));
        var history = Api.RunRequests[1].Chat!.History;
        Assert.Equal([new Core.Services.ChatTurn("Which contracts end in 2027?", "Acme ends in 2027 [1].")], history);
    }

    [Fact]
    public void Send_RunWithoutAnAnswer_SaysWhy()
    {
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange(
        [
            new RunStarted("run-1", "main"),
            new WidgetStarted("chat"),
            new WidgetFailed("chat", "The store \"Contracts\" has no search index yet.", "Build it."),
            new RunCompleted(RunStatus.Failed, [], 10),
        ]);
        var cut = OpenChat();

        Send(cut, "Anything?");

        cut.WaitForAssertion(() => Assert.Contains("has no search index yet", cut.Find(".chat-error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void NewChat_ForgetsTheConversation()
    {
        var cut = OpenChat();
        Send(cut, "Which contracts end in 2027?");
        cut.WaitForAssertion(() =>
        {
            Assert.Single(cut.FindAll(".chat-answer"));
            Assert.Empty(cut.FindAll("#chat-thinking"));
        });

        cut.On("#chat-new", each => each.Click());

        Assert.Empty(cut.FindAll(".chat-turn"));
        Assert.NotNull(cut.Find("#chat-empty"));
    }

    [Fact]
    public void Send_CarriesTheConversationIdAndNewChatStartsAnother()
    {
        var cut = OpenChat();
        Send(cut, "First?");
        WaitForAnswers(cut, 1);
        Send(cut, "Second?");
        WaitForAnswers(cut, 2);

        cut.On("#chat-new", each => each.Click());
        Send(cut, "Third?");
        WaitForAnswers(cut, 1);

        var ids = Api.RunRequests.Select(request => request.Chat!.ConversationId).ToList();
        Assert.All(ids, id => Assert.NotNull(id));
        Assert.Equal(ids[0], ids[1]);
        Assert.NotEqual(ids[1], ids[2]);
    }

    [Fact]
    public void Open_MemoryOn_ReopensTheLatestRememberedChat()
    {
        Preferences.Initialize(PreferencesDto.Default with { RememberChats = true });
        var remembered = Api.AddConversation(_project.Id, "Which contracts end in 2027?");

        var cut = OpenChat();
        cut.WaitForAssertion(() => Assert.Contains("Which contracts end in 2027?", cut.Find("#chat-turns").TextContent, StringComparison.Ordinal));
        Send(cut, "and their values?");
        WaitForAnswers(cut, 2);

        var chat = Assert.Single(Api.RunRequests).Chat!;
        Assert.Equal(remembered.Id, chat.ConversationId);
        Assert.Equal(new ChatTurn("Which contracts end in 2027?", "Answer to Which contracts end in 2027?"), Assert.Single(chat.History));
    }

    [Fact]
    public void Open_MemoryOnWithoutRememberedChats_StartsEmptyAndSaysMemoryIsOn()
    {
        Preferences.Initialize(PreferencesDto.Default with { RememberChats = true });

        var cut = OpenChat();

        Assert.Contains("Memory is on", cut.Find("#chat-empty").TextContent, StringComparison.Ordinal);
        Assert.Contains($"GetConversations {_project.Id}", Api.Calls);
    }

    [Fact]
    public void Open_MemoryOnButTheListFails_StartsEmpty()
    {
        Preferences.Initialize(PreferencesDto.Default with { RememberChats = true });
        Api.FailWith(nameof(INeuRailApi.GetConversationsAsync), new ApiException("The server answered 500.", 500));

        var cut = OpenChat();

        Assert.NotNull(cut.Find("#chat-empty"));
    }

    [Fact]
    public void Open_MemoryOff_AsksForNoChatAndSaysChatsAreForgotten()
    {
        Api.AddConversation(_project.Id, "Remembered while Memory was on");

        var cut = OpenChat();

        // The tab renders after the page's async load: wait for it rather than read it too early (flaky under a full run).
        cut.WaitForAssertion(() => Assert.Contains("forgotten when this page closes", cut.Find("#chat-empty").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("GetConversation", StringComparison.Ordinal));
    }

    [Fact]
    public void ChatTab_QuestionLinked_SaysHowToAskHere()
    {
        Api.Workflows[_project.Id] = (1, ChatWorkflow(questionLinked: true));
        var cut = OpenChat();

        Assert.NotNull(cut.Find("#chat-hint"));
        Assert.True(cut.Find("#chat-send").HasAttribute("disabled"));
    }

    [Fact]
    public void UseThis_NothingLinkedAfterTheConversation_IsNotOffered()
    {
        var cut = OpenChat();
        Send(cut, "Which contracts end in 2027?");
        WaitForAnswers(cut, 1);

        Assert.Empty(cut.FindAll(".chat-use"));
    }

    // R10.12: asking twice writes nothing; Use this is one more run that asks nothing and carries the chosen answer on.
    [Fact]
    public void UseThis_OnAnAnswer_RunsOnceMoreWithThatAnswerAndAsksNothing()
    {
        Api.Workflows[_project.Id] = (1, ChatWorkflow(questionLinked: false, followed: true));
        var cut = OpenChat();
        Send(cut, "Which contracts end in 2027?");
        WaitForAnswers(cut, 1);
        Send(cut, "and their values?");
        WaitForAnswers(cut, 2);
        Assert.All(Api.RunRequests, request => Assert.Null(request.Chat!.UseThis));

        cut.On("#chat-use-0", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(3, Api.RunRequests.Count));
        var chat = Api.RunRequests[2].Chat!;
        Assert.Equal(("Which contracts end in 2027?", 0, null), (chat.Message, chat.History.Count, chat.ConversationId));
        Assert.Equal(("Acme ends in 2027 [1].", "acme.pdf"), (chat.UseThis!.Text, Assert.Single(chat.UseThis.Citations).Path));
        Assert.Null(Api.RunRequests[2].TargetWidgetId);

        // It is no turn of the conversation: the two answers stay as they were.
        cut.On(screen => screen.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Chat").Click());
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".chat-answer").Count));
        Assert.Equal(2, cut.FindAll(".chat-use").Count);
    }

    private void Answer(string text, params Citation[] citations)
    {
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange(
        [
            new RunStarted("run-1", "main"),
            new WidgetStarted("chat"),
            new WidgetSucceeded("chat", [new OutputPreview("answer", "answer", text)], 900),
            new ResultPublished("chat", "Answer", "answer", JsonSerializer.SerializeToElement(new Answer(text, citations), JsonSerializerOptions.Web)),
            new RunCompleted(RunStatus.Succeeded, [], 950),
        ]);
    }

    private static void Send(IRenderedComponent<ProjectPage> cut, string message)
    {
        cut.On("#chat-message", each => each.Input(message));
        cut.On("#chat-send", each => each.Click());
    }

    private static void WaitForAnswers(IRenderedComponent<ProjectPage> cut, int count) =>
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(count, cut.FindAll(".chat-answer").Count);
            Assert.Empty(cut.FindAll("#chat-thinking"));
        });

    private IRenderedComponent<ProjectPage> OpenChat()
    {
        var cut = Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
        cut.WaitForAssertion(() => cut.Find("#run"));
        cut.On("#run", each => each.Click());
        // The tabs render after the run panel opens: wait for the Chat tab, then click it once.
        cut.WaitForAssertion(() => cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Chat"));
        cut.On(screen => screen.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Chat").Click());

        // The tab's content renders after the click, and after the page's async load under a busy test run: wait for it.
        cut.WaitForAssertion(() => cut.Find("#chat"));
        return cut;
    }

    private static WorkflowDocument ChatWorkflow(bool questionLinked, bool followed = false) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("source", TestWidgets.DataSource, new JsonObject { ["store"] = "$store:Contracts" }),
            Node("chat", TestWidgets.Chat, new JsonObject { ["credential"] = "Echo", ["model"] = "echo" }),
            Node("question", TestWidgets.TextInput, new JsonObject { ["value"] = "Hi" }),
            .. followed ? new[] { Node("after", TestWidgets.TextOutput, new JsonObject { ["title"] = "Report" }) } : [],
        ],
        Links =
        [
            new Link("source.knowledge", "chat.knowledge"),
            .. questionLinked ? new[] { new Link("question.text", "chat.question") } : [],
            .. followed ? new[] { new Link("chat.answer", "after.text") } : [],
        ],
        Viewport = new Viewport(0, 0, 1),
    };

    private static WidgetNode Node(string id, Core.Descriptors.WidgetDescriptor descriptor, JsonObject properties) => new()
    {
        Id = id,
        Type = descriptor.TypeId,
        Version = 1,
        Position = new Position(0, 0),
        Properties = properties,
    };
}
