using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>
/// The upgrades to the Hub (R10.13, DEC-173): LLM Chat and Ask Agent become a Hub with an Agent card, and Chat becomes
/// the Conversation with a Hub before it. Links, names, frames and input settings stay, and no setting is lost.
/// </summary>
public sealed class HubMigrationTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Migrations =
        [.. new ServiceCollection().AddNeuRailWidgets(typeof(AgentWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>()];

    public static TheoryData<string> BeforeTheHub => [.. Fixtures.BeforeTheHub];

    [Theory]
    [MemberData(nameof(BeforeTheHub))]
    public void Read_AProjectFromBeforeTheHub_HasOnlyWidgetsOfTheCatalog_AndASecondReadChangesNothing(string fixture)
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(AgentWidget).Assembly]);
        var options = new ProjectReadOptions { Migrations = Migrations };

        var read = ProjectSerializer.Read(Fixtures.Read(fixture), options);

        Assert.All(read.Issues, issue => Assert.Equal((IssueCodes.WidgetMigrated, IssueSeverity.Info), (issue.Code, issue.Severity)));
        Assert.All(read.Project!.Workflows[0].Widgets, node => Assert.True(catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.Version == node.Version, node.Type));
        var text = ProjectSerializer.Write(read.Project);
        var again = ProjectSerializer.Read(text, options);
        Assert.Empty(again.Issues);
        Assert.Equal(text, ProjectSerializer.Write(again.Project!));
    }

    [Fact]
    public void Read_TheSamplesFromBeforeTheHub_GiveTheFilesOfToday()
    {
        var options = new ProjectReadOptions { Migrations = Migrations };

        Assert.Equal(Fixtures.Read(Fixtures.HelloWorld), ProjectSerializer.Write(ProjectSerializer.Read(Fixtures.Read(Fixtures.BeforeTheHub[0]), options).Project!));
        Assert.Equal(Fixtures.Read(Fixtures.DocumentSummary), ProjectSerializer.Write(ProjectSerializer.Read(Fixtures.Read(Fixtures.BeforeTheHub[1]), options).Project!));
    }

    [Fact]
    public void LlmChat_BecomesAHubWithAnAgentCard_AndItsLinksKeepTheirEnds()
    {
        var llm = Node("llm", "flowchemy.llm-chat", 2, new() { ["agent"] = "Writer" }) with
        {
            Position = new Position(680, 120),
            Result = new ResultSettings { Name = "Greeting" },
            Inputs = new Dictionary<string, InputSettings> { ["prompt"] = new InputSettings { Names = ["ask"] }, ["ontology"] = new InputSettings { Names = ["map"] } },
        };

        var (workflow, issues) = Upgrade(
            [Node("ask", "flowchemy.start", 2), Node("map", "flowchemy.data-map", 1), llm, Node("doc", "flowchemy.document-writer", 2)],
            [new("ask.question", "llm.prompt"), new("map.ontology", "llm.ontology"), new("llm.response", "doc.content")]);

        var hub = workflow.Widgets.Single(node => node.Id == "llm");
        Assert.Equal((HubWidget.TypeId, 1, null), (hub.Type, hub.Version, hub.Label));
        Assert.Empty(hub.Properties!);
        Assert.Equal(new Position(680, 120), hub.Position);
        Assert.Equal("Greeting", hub.Result!.Name);
        Assert.Equal(["brief", "blueprint"], hub.Inputs!.Keys);
        Assert.Equal(("ask", "map"), (hub.Inputs["brief"].Names![0], hub.Inputs["blueprint"].Names![0]));

        var card = workflow.Widgets.Single(node => node.Id == "llm-agent");
        Assert.Equal((AgentWidget.TypeId, 2, "Writer", new Position(360, 0)), (card.Type, card.Version, card.Properties!["agent"]!.GetValue<string>(), card.Position));
        Assert.Equal(
            [new("ask.question", "llm.brief"), new("map.ontology", "llm.blueprint"), new("llm.answer", "doc.content"), new("llm-agent.out", "llm.agent")],
            workflow.Links);
        var issue = Assert.Single(issues);
        Assert.Equal((IssueCodes.WidgetMigrated, "widgets[2]"), (issue.Code, issue.Path));
        Assert.EndsWith("It is now a Hub, and its answer is the Hub's Answer. The Agent card \"llm-agent\" gives it the agent \"Writer\".", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LlmChat_WhoseResultNamedItsOutput_ShowsTheAnswerUnderThatName()
    {
        var llm = Node("llm", "flowchemy.llm-chat", 2, new() { ["agent"] = "Writer" }) with
        {
            Result = new ResultSettings { Outputs = new Dictionary<string, string> { ["response"] = "First, Second" } },
        };

        var (workflow, _) = Upgrade([llm], []);

        Assert.Equal(new Dictionary<string, string> { ["answer"] = "First, Second" }, workflow.Widgets[0].Result!.Outputs);
    }

    [Fact]
    public void LlmChat_ThatNamedNoAgent_BecomesAHubWithoutACard_AndSaysWhatToLink()
    {
        var (workflow, issues) = Upgrade([Node("llm", "flowchemy.llm-chat", 2)], []);

        Assert.Equal(HubWidget.TypeId, Assert.Single(workflow.Widgets).Type);
        Assert.Empty(workflow.Links);
        Assert.EndsWith("It named no agent: link an Agent card to its Agent input.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LlmChat_TwoThatNameOneAgent_ShareOneCard_AndACardInAFrameIsNotShared()
    {
        WidgetNode[] nodes =
        [
            Node("a", "flowchemy.llm-chat", 2, new() { ["agent"] = "Writer" }),
            Node("b", "flowchemy.llm-chat", 2, new() { ["agent"] = "writer" }),
            Node("c", "flowchemy.llm-chat", 2, new() { ["agent"] = "Other" }),
            Node("each", "flowchemy.for-each", 1),
            Node("inside", AgentWidget.TypeId, 2, new() { ["agent"] = "Other" }),
        ];
        var frame = new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = ["inside"] };

        var (workflow, _) = Upgrade(nodes, [], frame);

        Assert.Equal(["a", "b", "c", "each", "inside", "a-agent", "c-agent"], workflow.Widgets.Select(node => node.Id));
        Assert.Equal(
            [new("a-agent.out", "a.agent"), new("a-agent.out", "b.agent"), new("c-agent.out", "c.agent")],
            workflow.Links);
        Assert.Equal(["inside"], workflow.Frames![0].Widgets);
    }

    [Fact]
    public void LlmChat_AFormulaThatReadItsResponse_ReadsItsAnswer_AndTheStepKeepsItsName()
    {
        WidgetNode[] nodes =
        [
            Node("llm", "flowchemy.llm-chat", 2, new() { ["agent"] = "Writer" }),
            Node("named", "flowchemy.llm-chat", 2, new() { ["agent"] = "Writer" }) with { Label = "Judge" },
            Node("if", "flowchemy.if-else", 1, new()
            {
                ["condition"] = "steps.LLM Chat.response contains \"yes\" and steps.Judge.response != steps.Judge.responses",
                ["rows"] = new JsonArray(new JsonObject { ["value"] = "steps.llm chat.response" }, 3),
                ["other"] = "steps.Someone Else.response",
            }),
        ];

        var (workflow, _) = Upgrade(nodes, []);

        var properties = workflow.Widgets.Single(node => node.Id == "if").Properties!;
        Assert.Equal("steps.LLM Chat.answer contains \"yes\" and steps.Judge.answer != steps.Judge.responses", properties["condition"]!.GetValue<string>());
        Assert.Equal("steps.llm chat.answer", properties["rows"]![0]!["value"]!.GetValue<string>());
        Assert.Equal(3, properties["rows"]![1]!.GetValue<int>());
        Assert.Equal("steps.Someone Else.response", properties["other"]!.GetValue<string>());

        // No label of its own, and a formula reads it by its widget's old name: it keeps that name.
        Assert.Equal(["LLM Chat", "Judge"], workflow.Widgets.Take(2).Select(node => node.Label));
    }

    [Fact]
    public void AskAgent_InALeadsFrame_BecomesTheHubThatHelps_AndItsCardStandsOutsideTheFrame()
    {
        WidgetNode[] nodes =
        [
            Node("lead", LeadAgentWidget.TypeId, 2, new() { ["agent"] = "Boss" }),
            Node("clerk", "flowchemy.ask-agent", 1, new() { ["agent"] = "Order clerk" }) with { Label = "Order clerk", Position = new Position(900, 400) },
            Node("doc", "flowchemy.data-source", 1),
        ];
        var frame = new Frame { Id = "team", Owner = "lead", Position = new Position(860, 360), Size = new CanvasSize(400, 200), Widgets = ["clerk"] };

        var (workflow, _) = Upgrade(nodes, [new("lead.toHelpers", "clerk.question"), new("doc.documents", "clerk.context"), new("clerk.answer", "lead.fromHelpers")], frame);

        var clerk = workflow.Widgets.Single(node => node.Id == "clerk");
        Assert.Equal((HubWidget.TypeId, 1, "Order clerk"), (clerk.Type, clerk.Version, clerk.Label));
        Assert.Equal(
            [new("lead.toHelpers", "clerk.brief"), new("doc.documents", "clerk.context"), new("clerk.answer", "lead.fromHelpers"), new("clerk-agent.out", "clerk.agent")],
            workflow.Links);
        Assert.Equal(["clerk"], Assert.Single(workflow.Frames!).Widgets);
        Assert.Equal(new Position(580, 240), workflow.Widgets.Single(node => node.Id == "clerk-agent").Position);
    }

    [Fact]
    public void AgentFromBeforeAgents_GoesAllTheWayToAHub()
    {
        // The Agent that ran (version 1) is Ask Agent since DEC-172 and a Hub since DEC-173: one read does both.
        var context = new MigrationContext([], []);
        var issues = new List<ValidationIssue>();
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Node("a", "flowchemy.agent", 1, new() { ["credential"] = "Echo", ["model"] = "echo", ["tools"] = new JsonArray("find_order"), ["purpose"] = "Finds orders" })],
        };

        var upgraded = WidgetMigrations.Apply(workflow, Migrations, issues, context);

        Assert.Equal([(HubWidget.TypeId, 1), (AgentWidget.TypeId, 2)], upgraded.Widgets.Select(node => (node.Type, node.Version)));
        var agent = Assert.Single(context.Made);
        Assert.Equal((agent.Name, "Finds orders"), (upgraded.Widgets[1].Properties!["agent"]!.GetValue<string>(), agent.Purpose));
        Assert.Equal(["find_order"], agent.Tools);
        Assert.Equal([new Link("a-agent.out", "a.agent")], upgraded.Links);
        Assert.Single(issues);
    }

    [Fact]
    public void Chat_BecomesTheConversationWithAHubBeforeIt_AndWhatWasLinkedMovesToTheHub()
    {
        var chat = Node("chat", ConversationWidget.TypeId, 2, new() { ["agent"] = "Analyst", ["topK"] = 4, ["showSources"] = false }) with
        {
            Label = "Ask HR",
            Position = new Position(900, 300),
            Result = new ResultSettings { Name = "Chat's answer" },
            Inputs = new Dictionary<string, InputSettings> { ["knowledge"] = new InputSettings { Names = ["files"] }, ["question"] = new InputSettings { Names = ["asked"] } },
        };

        var (workflow, issues) = Upgrade(
            [Node("files", "flowchemy.data-source", 1), Node("staff", "flowchemy.data-table", 1), Node("map", "flowchemy.data-map", 1), Node("how", "flowchemy.brief", 2), chat, Node("doc", "flowchemy.document-writer", 2)],
            [new("files.knowledge", "chat.knowledge"), new("staff.source", "chat.tables"), new("map.ontology", "chat.ontology"), new("how.prompt", "chat.brief"), new("chat.answer", "doc.content")]);

        var conversation = workflow.Widgets.Single(node => node.Id == "chat");
        Assert.Equal((ConversationWidget.TypeId, 3, "Ask HR", "Chat's answer"), (conversation.Type, conversation.Version, conversation.Label, conversation.Result!.Name));
        Assert.Equal(["topK", "showSources"], conversation.Properties!.Select(property => property.Key));
        Assert.Equal(["question"], conversation.Inputs!.Keys);

        var hub = workflow.Widgets.Single(node => node.Id == "chat-hub");
        Assert.Equal((HubWidget.TypeId, 1, new Position(580, 300)), (hub.Type, hub.Version, hub.Position));
        Assert.Equal(("knowledge", "files"), (Assert.Single(hub.Inputs!).Key, hub.Inputs!["knowledge"].Names![0]));
        Assert.Equal("Analyst", workflow.Widgets.Single(node => node.Id == "chat-hub-agent").Properties!["agent"]!.GetValue<string>());
        Assert.Equal(
            [
                new("files.knowledge", "chat-hub.knowledge"), new("staff.source", "chat-hub.tables"), new("map.ontology", "chat-hub.blueprint"), new("how.prompt", "chat-hub.brief"),
                new("chat.answer", "doc.content"), new("chat-hub.hub", "chat.hub"), new("chat-hub-agent.out", "chat-hub.agent"),
            ],
            workflow.Links);
        Assert.Contains("What is linked after it runs when you press Use this.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Chat_WithALinkedQuestion_KeepsItOnTheConversation()
    {
        var (workflow, _) = Upgrade(
            [Node("ask", "flowchemy.start", 2), Node("chat", ConversationWidget.TypeId, 2, new() { ["agent"] = "Analyst" })],
            [new("ask.question", "chat.question")]);

        Assert.Equal([new("ask.question", "chat.question"), new("chat-hub.hub", "chat.hub"), new("chat-hub-agent.out", "chat-hub.agent")], workflow.Links);
    }

    [Fact]
    public void Chat_InAFrame_HasItsHubInTheFrameToo_AndIdsThatAreTakenGetANumber()
    {
        WidgetNode[] nodes =
        [
            Node("each", "flowchemy.for-each", 1),
            Node("chat", ConversationWidget.TypeId, 2),
            Node("chat-hub", "flowchemy.brief", 2),
        ];
        var frame = new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = ["chat"] };

        var (workflow, issues) = Upgrade(nodes, [new("each.item", "chat.question")], frame);

        Assert.Equal(["chat", "chat-hub-2"], workflow.Frames![0].Widgets);
        Assert.Equal(HubWidget.TypeId, workflow.Widgets.Single(node => node.Id == "chat-hub-2").Type);
        Assert.Contains(new Link("chat-hub-2.hub", "chat.hub"), workflow.Links);
        Assert.EndsWith("It named no agent: link an Agent card to the Hub.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migrations_OfTheHub_NameWhatTheyUpgrade()
    {
        Assert.Equal(("flowchemy.llm-chat", 2), (new LlmChatHubMigration().WidgetType, new LlmChatHubMigration().FromVersion));
        Assert.Equal(("flowchemy.ask-agent", 1), (new AskAgentHubMigration().WidgetType, new AskAgentHubMigration().FromVersion));
        Assert.Equal(("flowchemy.chat", 2), (new ChatConversationMigration().WidgetType, new ChatConversationMigration().FromVersion));
        Assert.Throws<ArgumentNullException>(() => new LlmChatHubMigration().Migrate(null!, Node("a", "flowchemy.llm-chat", 2)));
        Assert.Throws<ArgumentNullException>(() => new ChatConversationMigration().Migrate(new WorkflowDocument { Id = "main", Name = "Main" }, null!));
    }

    [Fact]
    public void Extract_BecomesDataWithAHubAndAnAgentCard_AndKeepsItsDocumentsFieldsAndCorrections()
    {
        var fields = new JsonObject { ["client"] = "text: the client" };
        var corrections = new JsonArray(new JsonObject { ["subject"] = "acme.client", ["action"] = "confirm" });
        var extract = Node("extract", "flowchemy.extract", 2, new() { ["agent"] = "Reader", ["fields"] = fields, ["overrides"] = corrections, ["name"] = "Contracts" }) with
        {
            Position = new Position(600, 80),
            Result = new ResultSettings { Name = "Contracts" },
        };

        var (workflow, issues) = Upgrade(
            [Node("files", "flowchemy.data-source", 3), extract, Node("calc", "flowchemy.calculate", 2)],
            [new Link("files.documents", "extract.documents"), new Link("extract.table", "calc.tables")],
            new Frame { Id = "f1", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = ["extract"] });

        var data = workflow.Widgets.Single(node => node.Id == "extract");
        Assert.Equal((3, "Contracts"), (data.Version, data.Result!.Name));
        Assert.Null(data.Properties!["agent"]);
        Assert.Equal("text: the client", (string?)data.Properties["fields"]!["client"]);
        Assert.Equal("acme.client", (string?)data.Properties["overrides"]![0]!["subject"]);
        var hub = workflow.Widgets.Single(node => node.Type == "flowchemy.hub");
        var card = workflow.Widgets.Single(node => node.Type == "flowchemy.agent");
        Assert.Equal(("extract-hub", "Reader"), (hub.Id, (string?)card.Properties!["agent"]));
        Assert.Equal(
            ["files.documents>extract.documents", "extract.table>calc.tables", "extract-hub.hub>extract.hub", $"{card.Id}.out>extract-hub.agent"],
            workflow.Links.Select(link => $"{link.From}>{link.To}"));
        Assert.Contains("extract-hub", workflow.Frames!.Single().Widgets);
        var issue = Assert.Single(issues, issue => issue.Message.Contains("Extract is now Data", StringComparison.Ordinal));
        Assert.Equal((IssueCodes.WidgetMigrated, IssueSeverity.Info), (issue.Code, issue.Severity));
        Assert.Contains("\"Reader\"", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Extract_ThatNamedNoAgent_GetsAHubAndIsToldToLinkAnAgentCard()
    {
        var (workflow, issues) = Upgrade([Node("extract", "flowchemy.extract", 2, new() { ["fields"] = new JsonObject { ["client"] = "text" } })], []);

        Assert.DoesNotContain(workflow.Widgets, node => node.Type == "flowchemy.agent");
        Assert.Equal("extract-hub.hub>extract.hub", Assert.Single(workflow.Links.Select(link => $"{link.From}>{link.To}")));
        Assert.Contains("link an Agent card to the Hub", Assert.Single(issues).Message, StringComparison.Ordinal);
        Assert.Equal(("flowchemy.extract", 2), (new ExtractDataMigration().WidgetType, new ExtractDataMigration().FromVersion));
    }

    private static WidgetNode Node(string id, string type, int version, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = version, Position = new Position(0, 0), Properties = properties };

    private static (WorkflowDocument Workflow, List<ValidationIssue> Issues) Upgrade(WidgetNode[] widgets, Link[] links, Frame? frame = null)
    {
        var issues = new List<ValidationIssue>();
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = widgets, Links = links, Frames = frame is null ? null : [frame] };
        return (WidgetMigrations.Apply(workflow, Migrations, issues, new MigrationContext([], [])), issues);
    }
}
