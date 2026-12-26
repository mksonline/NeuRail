using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Widgets.Inputs;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Inputs;

/// <summary>Start and Text Input become Variables (R9.12): the same questions, the same texts, every link and formula kept.</summary>
public sealed class VariablesMigrationTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Migrations =
        [.. new ServiceCollection().AddNeuRailWidgets(typeof(VariablesWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>()];

    [Fact]
    public void Start_ItsLines_AreRowsAskedBeforeARun()
    {
        var (workflow, issues) = Upgrade([Node("start", "flowchemy.start", new() { ["inputs"] = new JsonObject { ["margin"] = "number, required = 0.10", ["who"] = "text", ["odd"] = "date" } }, "Start")], []);

        Assert.Equal(
            [
                new("margin") { From = VariableSource.Run, Type = VariableType.Number, Required = true, Value = "0.10" },
                new("who") { From = VariableSource.Run },
                new("odd") { From = VariableSource.Run },
            ],
            Rows(workflow.Widgets[0]));
        Assert.Equal((2, "Start"), (workflow.Widgets[0].Version, workflow.Widgets[0].Label));
        Assert.EndsWith("It couldn't read the line for odd, so check that row.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TextInputs_WithAStart_JoinItAndKeepTheirLinks()
    {
        var (workflow, issues) = Upgrade(
            [
                Text("a", "Who is it for?", "New hires"), Text("b", null, "One\nTwo"), Node("brief", "flowchemy.brief", new() { ["brief"] = "{input}" }) with { Version = 2 },
                Node("start", "flowchemy.start", new() { ["inputs"] = new JsonObject { ["margin"] = "number" } }),
            ],
            [new("a.text", "brief.input") { Name = "audience" }, new("b.text", "brief.input"), new("start.values", "brief.input")]);

        Assert.Equal(["brief", "start"], workflow.Widgets.Select(node => node.Id));
        Assert.Equal(["margin", "WhoIsItFor", "Text"], Rows(workflow.Widgets[1]).Select(row => row.Name));
        Assert.Equal((VariableType.LongText, "One\nTwo"), (Rows(workflow.Widgets[1])[2].Type, Rows(workflow.Widgets[1])[2].Value));
        Assert.Equal([new("start.whoIsItFor", "brief.input") { Name = "audience" }, new("start.text", "brief.input"), new("start.values", "brief.input")], workflow.Links);
        Assert.Equal(3, issues.Count);
        Assert.All(issues, issue => Assert.Equal("widgets[1]", issue.Path));
    }

    [Fact]
    public void TextInputs_WithoutAStart_BecomeOneVariablesWhereTheFirstStood()
    {
        var (workflow, _) = Upgrade(
            [Text("a", "Name", "World") with { Position = new Position(80, 120) }, Text("b", "Name", "Again"), Node("llm", "flowchemy.llm-chat")],
            [new("a.text", "llm.prompt"), new("b.text", "llm.system")]);

        Assert.Equal(("a", "flowchemy.start", 2, new Position(80, 120)), (workflow.Widgets[0].Id, workflow.Widgets[0].Type, workflow.Widgets[0].Version, workflow.Widgets[0].Position));
        Assert.Null(workflow.Widgets[0].Label);
        Assert.Equal([new("Name") { Value = "World" }, new("NameText") { Value = "Again" }], Rows(workflow.Widgets[0]));
        Assert.Equal([new("a.name", "llm.prompt"), new("a.nameText", "llm.system")], workflow.Links);
    }

    // $var:Audience was the workspace's until now, and Total is what a step sets: neither may change its meaning.
    [Fact]
    public void TextInput_NamedLikeAVariableInUse_GetsAnotherName()
    {
        var (workflow, _) = Upgrade(
            [
                Text("a", "Audience", "New hires"), Text("b", "Total", "none"),
                Node("brief", "flowchemy.brief", new() { ["brief"] = "For $var:Audience" }) with { Version = 2 },
                Node("set", "flowchemy.set-variable", new() { ["name"] = "Total", ["value"] = "1 + 1" }),
            ],
            []);

        Assert.Equal(["AudienceText", "TotalText"], Rows(workflow.Widgets[0]).Select(row => row.Name));
        Assert.Equal("For $var:Audience", workflow.Widgets[1].Properties!["brief"]!.GetValue<string>());
    }

    [Fact]
    public void Formulas_ThatReadTheText_ReadTheVariable_AndProseStays()
    {
        var (workflow, _) = Upgrade(
            [
                Text("in-1", "Client", "Acme"),
                Node("if", "flowchemy.if-else", new() { ["condition"] = "steps.Client.text == 'Acme' && steps.Other.text != ''" }),
                Node("brief", "flowchemy.brief", new() { ["brief"] = "Write steps.Client.text in the manual." }) with { Version = 2 },
            ],
            []);

        Assert.Equal("$var:Client == 'Acme' && steps.Other.text != ''", workflow.Widgets[1].Properties!["condition"]!.GetValue<string>());
        Assert.Equal("Write steps.Client.text in the manual.", workflow.Widgets[2].Properties!["brief"]!.GetValue<string>());
    }

    [Fact]
    public void TextInput_ShownByATextOutput_IsShownByVariablesUnderTheSameTitle()
    {
        var (workflow, _) = Upgrade(
            [Text("a", "Name", "World"), Node("out", "flowchemy.text-output", new() { ["title"] = "Greeting" }), Text("b", "Other", "x"), Node("out2", "flowchemy.text-output", new() { ["title"] = "Second" })],
            [new("a.text", "out.text"), new("b.text", "out2.text")]);

        Assert.Equal(new Dictionary<string, string> { ["name"] = "Greeting", ["other"] = "Second" }, Assert.Single(workflow.Widgets).Result!.Outputs);
    }

    public static TheoryData<string, bool> InPlace => new() { { "Item {{index}}: {{item}} {ok}", false }, { "Plain", true } };

    [Theory]
    [MemberData(nameof(InPlace))]
    public void TextInput_InsideAFrame_ThatUsesTheItemOrFeedsTheOwner_BecomesABrief(string text, bool toTheOwner)
    {
        var (workflow, _) = Upgrade(
            [Node("each", "flowchemy.for-each"), Text("t", "Line", text), Node("llm", "flowchemy.llm-chat")],
            [new("t.text", toTheOwner ? "each.result" : "llm.prompt")],
            new Frame { Id = "f", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["t", "llm"] });

        var brief = workflow.Widgets[1];
        Assert.Equal(("flowchemy.brief", 2, toTheOwner ? "Plain" : "Item {{index}}: {{item}} {{ok}}"), (brief.Type, brief.Version, brief.Properties!["brief"]!.GetValue<string>()));
        Assert.Equal("t.prompt", workflow.Links[0].From);
        Assert.Equal(["t", "llm"], workflow.Frames![0].Widgets);
    }

    [Fact]
    public void TextInput_InsideAFrame_WithAPlainText_LeavesTheFrameForVariables()
    {
        var (workflow, _) = Upgrade(
            [Node("each", "flowchemy.for-each"), Text("t", "Rules", "Be brief"), Node("llm", "flowchemy.llm-chat")],
            [new("t.text", "llm.system"), new("each.item", "llm.prompt"), new("llm.response", "each.result")],
            new Frame { Id = "f", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["t", "llm"] });

        Assert.Equal("flowchemy.start", workflow.Widgets[1].Type);
        Assert.Equal(["llm"], workflow.Frames![0].Widgets);
        Assert.Equal("t.rules", workflow.Links[0].From);
    }

    [Fact]
    public void TextInput_ThatReadsWhatAStepSets_StaysAfterThatStepAsABrief()
    {
        var (workflow, _) = Upgrade(
            [Node("set", "flowchemy.set-variable", new() { ["name"] = "Total", ["value"] = "1 + 1" }), Text("t", "Line", "Total: $var:Total")], []);

        Assert.Equal(("flowchemy.brief", "Total: $var:Total"), (workflow.Widgets[1].Type, workflow.Widgets[1].Properties!["brief"]!.GetValue<string>()));
    }

    [Fact]
    public void TextInputs_MoreThanAWidgetHolds_TheRestBecomeBriefs()
    {
        var (workflow, _) = Upgrade([.. Enumerable.Range(0, VariableRow.MaxRows + 2).Select(i => Text($"t{i}", $"T{i}", "x"))], []);

        Assert.Equal(VariableRow.MaxRows, Rows(workflow.Widgets[0]).Count);
        Assert.Equal(["flowchemy.start", "flowchemy.brief", "flowchemy.brief"], workflow.Widgets.Select(node => node.Type));
    }

    // Security review of M32 to M34: each text shown as a result keeps its name, and the file can be read again.
    [Fact]
    public void TextInputs_EachShownByATextOutput_MergeIntoAWorkflowThatReadsBack()
    {
        var count = VariableRow.MaxRows;
        var (workflow, _) = Upgrade(
            [.. Enumerable.Range(0, count).Select(i => Text($"t{i}", $"T{i}", "x")), .. Enumerable.Range(0, count).Select(i => Node($"o{i}", "flowchemy.text-output", new() { ["title"] = $"Shown {i}" }))],
            [.. Enumerable.Range(0, count).Select(i => new Link($"t{i}.text", $"o{i}.text"))]);

        Assert.Equal(count, Assert.Single(workflow.Widgets).Result!.Outputs!.Count);
        Assert.Empty(WorkflowSerializer.Read(WorkflowSerializer.Write(workflow)).Issues);
    }

    private static IReadOnlyList<VariableRow> Rows(WidgetNode node) => VariableRow.ReadAll(node.Properties!["rows"]);

    private static WidgetNode Text(string id, string? label, string text) => Node(id, "flowchemy.text-input", new() { ["value"] = text }, label);

    private static WidgetNode Node(string id, string type, JsonObject? properties = null, string? label = null) =>
        new() { Id = id, Type = type, Version = 1, Label = label, Position = new Position(0, 0), Properties = properties };

    // Read twice: an upgraded workflow is left as it is.
    private static (WorkflowDocument Workflow, List<ValidationIssue> Issues) Upgrade(WidgetNode[] widgets, Link[] links, params Frame[] frames)
    {
        var issues = new List<ValidationIssue>();
        var workflow = WidgetMigrations.Apply(
            new WorkflowDocument { Id = "main", Name = "Main", Widgets = widgets, Links = links, Frames = frames.Length == 0 ? null : frames }, Migrations, issues);
        Assert.Same(workflow, WidgetMigrations.Apply(workflow, Migrations, []));
        return (workflow, issues);
    }
}
