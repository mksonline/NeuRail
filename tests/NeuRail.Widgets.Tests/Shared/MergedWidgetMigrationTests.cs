using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Prompts;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>The widgets that merged or went in Iteration 9 (R9.5 to R9.7): an old workflow opens on the new ones and gives what it gave.</summary>
public sealed class MergedWidgetMigrationTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Migrations =
        [.. new ServiceCollection().AddNeuRailWidgets(typeof(BriefWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>()];

    private static ProjectReadOptions Options => new() { Migrations = Migrations };

    public static TheoryData<string> Before => [.. Fixtures.BeforeIteration9];

    [Theory]
    [MemberData(nameof(Before))]
    public void Read_AProjectFromBefore_HasOnlyWidgetsOfTheCatalog_AndASecondReadChangesNothing(string fixture)
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(BriefWidget).Assembly]);

        var read = ProjectSerializer.Read(Fixtures.Read(fixture), Options);

        Assert.All(read.Issues, issue => Assert.Equal((IssueCodes.WidgetMigrated, IssueSeverity.Info), (issue.Code, issue.Severity)));
        Assert.All(read.Project!.Workflows[0].Widgets, node => Assert.True(catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.Version == node.Version, node.Type));
        var text = ProjectSerializer.Write(read.Project!);
        var again = ProjectSerializer.Read(text, Options);
        Assert.Empty(again.Issues);
        Assert.Equal(text, ProjectSerializer.Write(again.Project!));
    }

    [Fact]
    public void TextOutput_GivesItsTitleToTheWidgetThatFedIt()
    {
        var (workflow, issues) = Upgrade(
            [Node("llm", "flowchemy.llm-chat"), Node("result", "flowchemy.text-output", new() { ["title"] = "Greeting" })],
            [new("llm.response", "result.text")]);

        var llm = Assert.Single(workflow.Widgets);
        Assert.Equal("Greeting", llm.Result!.Outputs!["answer"]);
        Assert.Empty(workflow.Links);
        var issue = Assert.Single(issues, each => each.Message.Contains("removed", StringComparison.Ordinal));
        Assert.Equal("widgets[0]", issue.Path);
        Assert.Equal("Widget \"result\" isn't needed any more and was removed. \"llm\" shows its own result as \"Greeting\".", issue.Message);

        // The other is LLM Chat's own upgrade, in one note: it named an agent of the project (DEC-172), and is a Hub now (DEC-173).
        Assert.Equal(2, issues.Count);
        Assert.Equal((HubWidget.TypeId, 1), (llm.Type, llm.Version));
    }

    // Security review of M32 to M34: every old node asked every other one, and the rows, again. Minutes then; about a second now.
    [Fact]
    public void Upgrade_ManyOldWidgetsBesideAFarTooLongList_StaysQuick()
    {
        var rows = new JsonArray([.. Enumerable.Range(0, 100_000).Select(i => (JsonNode)new JsonObject { ["name"] = $"V{i}", ["value"] = "steps" })]);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var workflow = WidgetMigrations.Apply(
            new WorkflowDocument
            {
                Id = "main",
                Name = "Main",
                Widgets =
                [
                    Node("start", "flowchemy.start", new() { ["rows"] = rows }) with { Version = 2 },
                    .. Enumerable.Range(0, 240).Select(i => Node($"p{i}", "flowchemy.prompt-template", new() { ["template"] = "Hi" })),
                    .. Enumerable.Range(0, 240).Select(i => Node($"t{i}", "flowchemy.text-input", new() { ["value"] = "x" })),
                ],
            },
            Migrations,
            []);

        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 20);
        Assert.Equal(480, workflow.Widgets.Count(node => node.Type == "flowchemy.brief"));
    }

    [Fact]
    public void PromptTemplate_WithAPropertyItsTypeNeverHad_StillOpens()
    {
        var (workflow, _) = Upgrade([Node("p", "flowchemy.prompt-template", new() { ["brief"] = "odd", ["template"] = "Say hello" })], []);

        Assert.Equal("Say hello", Assert.Single(workflow.Widgets).Properties!["brief"]!.GetValue<string>());
    }

    [Fact]
    public void ShownResults_TwoFedByOneOutput_KeepBothNamesJoined_AndByTwoOutputs_OneNameEach()
    {
        var (workflow, _) = Upgrade(
            [
                Node("llm", "flowchemy.llm-chat"), Node("a", "flowchemy.text-output", new() { ["title"] = "First" }), Node("b", "flowchemy.end", new() { ["name"] = "Second" }),
                Node("if", "flowchemy.if-else"), Node("yes", "flowchemy.end", new() { ["name"] = "Approved" }), Node("no", "flowchemy.end"),
            ],
            [new("llm.response", "a.text"), new("llm.response", "b.result"), new("llm.response", "if.input"), new("if.yes", "yes.result"), new("if.no", "no.result")]);

        Assert.Equal(["llm", "if"], workflow.Widgets.Select(node => node.Id));
        Assert.Equal(new Dictionary<string, string> { ["answer"] = "First, Second" }, workflow.Widgets[0].Result!.Outputs);
        Assert.Equal(new Dictionary<string, string> { ["yes"] = "Approved", ["no"] = "Result" }, workflow.Widgets[1].Result!.Outputs);
    }

    // The widget that takes the name may itself be upgraded, and its output get another id.
    [Fact]
    public void TextOutput_ListedBeforeTheWidgetThatFedIt_NamesTheOutputAsItIsNow()
    {
        var (workflow, _) = Upgrade(
            [Node("captions", "flowchemy.text-output", new() { ["title"] = "Captions" }), Node("video", "flowchemy.doodle-video", new() { ["store"] = "$store:Docs", ["path"] = "Videos" })],
            [new("video.captionsPath", "captions.text")]);

        Assert.Equal(new Dictionary<string, string> { ["captionsFile"] = "Captions" }, workflow.Widgets.Single(node => node.Id == "video").Result!.Outputs);
    }

    [Fact]
    public void ShownResults_NothingLinked_JustGo()
    {
        var (workflow, issues) = Upgrade([Node("result", "flowchemy.text-output"), Node("end", "flowchemy.end")], []);

        Assert.Empty(workflow.Widgets);
        Assert.Equal(2, issues.Count);
        Assert.All(issues, issue => Assert.Null(issue.Path));
    }

    [Fact]
    public void TextOutput_InAFrame_LeavesTheFrame_ButOneThatShowsEachItemBecomesABrief()
    {
        WidgetNode[] nodes =
        [
            Node("each", "flowchemy.for-each"), Node("llm", "flowchemy.llm-chat"),
            Node("line", "flowchemy.text-output", new() { ["title"] = "Line" }), Node("item", "flowchemy.text-output", new() { ["title"] = "Item {{index}}" }),
        ];
        var frame = new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = ["llm", "line", "item"] };

        var (workflow, _) = Upgrade(nodes, [new("each.item", "llm.prompt"), new("llm.response", "each.result"), new("llm.response", "line.text"), new("each.item", "item.text")], frame);

        Assert.Equal(["llm", "item"], workflow.Frames![0].Widgets);
        var item = workflow.Widgets.Single(node => node.Id == "item");
        Assert.Equal((BriefWidget.TypeId, 2, "{input}"), (item.Type, item.Version, item.Properties!["brief"]!.GetValue<string>()));
        Assert.Equal((true, "Item {{index}}"), (item.Result!.Show, item.Result.Name));
        Assert.Contains(new Link("each.item", "item.input"), workflow.Links);
        Assert.Equal("Line", workflow.Widgets.Single(node => node.Id == "llm").Result!.Outputs!["answer"]);
    }

    [Fact]
    public async Task PromptTemplate_WritesItsVariablesIntoTheText_AndGivesTheSamePrompt()
    {
        var (workflow, _) = Upgrade(
            [
                Node("name", "flowchemy.llm-chat"),
                Node("greeting", "flowchemy.prompt-template", new()
                {
                    ["template"] = "Hi {who}, {{who}}: {input} as {json}, {tone}.",
                    ["variables"] = new JsonObject { ["who"] = "Ada {input}", ["json"] = "{\"a\": {\"b\": 1}}", ["tone"] = "never used", ["input"] = "nor this", ["extra"] = "nor that" },
                }),
            ],
            [new("name.response", "greeting.input"), new("name.response", "greeting.input") { Name = "tone" }]);

        var brief = workflow.Widgets[1];
        Assert.Equal((BriefWidget.TypeId, 2), (brief.Type, brief.Version));
        Assert.Equal(["brief"], brief.Properties!.Select(property => property.Key));
        Assert.Equal(2, workflow.Links.Count);
        var harness = new WidgetTestHarness<BriefWidget>(w => w.Brief = brief.Properties!["brief"]!.GetValue<string>()).WithInput(w => w.Input, "tone", "kindly").WithInput(w => w.Input, "tea");
        await harness.RunAsync(TestContext.Current.CancellationToken);

        // What version 1 gave: a value is never read for placeholders of its own, and a link wins over a value.
        Assert.Equal("Hi Ada {input}, {who}: tea as {\"a\": {\"b\": 1}}, kindly.", harness.Output(w => w.Prompt)!.Replace("kindly\n\ntea", "tea", StringComparison.Ordinal));
    }

    [Fact]
    public void PromptTemplate_ReadByItsNameInAFormula_KeepsThatName()
    {
        var formula = Node("if", "flowchemy.if-else", new() { ["condition"] = "steps[\"Prompt Template\"].prompt == \"x\"" });

        var (read, _) = Upgrade([Node("t", "flowchemy.prompt-template"), formula], []);
        var (plain, _) = Upgrade([Node("t", "flowchemy.prompt-template")], []);

        Assert.Equal("Prompt Template", read.Widgets[0].Label);
        Assert.Null(plain.Widgets[0].Label);
    }

    [Fact]
    public void DocumentLoader_BecomesADataSourceWithTheSameFilesAndLinks()
    {
        var file = new JsonObject { ["file"] = new JsonObject { ["id"] = "f", ["name"] = "a.md" } };
        var (workflow, _) = Upgrade(
            [Node("a", "flowchemy.document-loader", file), Node("b", "flowchemy.document-loader", new() { ["store"] = "$store:Docs", ["path"] = "2026" }), Node("out", "flowchemy.text-output")],
            [new("a.documents", "out.text")]);

        Assert.All(workflow.Widgets, node => Assert.Equal(("flowchemy.data-source", 1), (node.Type, node.Version)));
        Assert.Equal("a.md", workflow.Widgets[0].Properties!["file"]!["name"]!.GetValue<string>());
        Assert.Equal(string.Empty, workflow.Widgets[0].Result!.Outputs!["documents"]);
        Assert.Equal("2026", workflow.Widgets[1].Properties!["path"]!.GetValue<string>());
    }

    private static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    private static (WorkflowDocument Workflow, List<ValidationIssue> Issues) Upgrade(WidgetNode[] widgets, Link[] links, params Frame[] frames)
    {
        var issues = new List<ValidationIssue>();
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = widgets, Links = links, Frames = frames.Length == 0 ? null : frames };
        return (WidgetMigrations.Apply(workflow, Migrations, issues), issues);
    }
}
