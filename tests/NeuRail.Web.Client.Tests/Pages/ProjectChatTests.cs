using System.Text.Json;
using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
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
        cut.Find(".citation button").Click();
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

        cut.Find("#chat-new").Click();

        Assert.Empty(cut.FindAll(".chat-turn"));
        Assert.NotNull(cut.Find("#chat-empty"));
    }

    [Fact]
    public void ChatTab_QuestionLinked_SaysHowToAskHere()
    {
        Api.Workflows[_project.Id] = (1, ChatWorkflow(questionLinked: true));
        var cut = OpenChat();

        Assert.NotNull(cut.Find("#chat-hint"));
        Assert.True(cut.Find("#chat-send").HasAttribute("disabled"));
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
        cut.Find("#chat-message").Input(message);
        cut.Find("#chat-send").Click();
    }

    private IRenderedComponent<ProjectPage> OpenChat()
    {
        var cut = Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
        cut.WaitForAssertion(() => cut.Find("#run"));
        cut.Find("#run").Click();
        cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Chat").Click();
        return cut;
    }

    private static WorkflowDocument ChatWorkflow(bool questionLinked) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("source", TestWidgets.DataSource, new JsonObject { ["store"] = "$store:Contracts" }),
            Node("chat", TestWidgets.Chat, new JsonObject { ["credential"] = "Echo", ["model"] = "echo" }),
            Node("question", TestWidgets.TextInput, new JsonObject { ["value"] = "Hi" }),
        ],
        Links = questionLinked
            ? [new Link("source.knowledge", "chat.knowledge"), new Link("question.text", "chat.question")]
            : [new Link("source.knowledge", "chat.knowledge")],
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
