using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Flow;
using NeuRail.Widgets.Inputs;
using NeuRail.Widgets.Loaders;
using NeuRail.Widgets.Prompts;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Show as result (R9.4, DEC-160): a widget's own result, by itself at the end of a workflow and by choice elsewhere.</summary>
public sealed class ShowResultTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WidgetNode Source(string value) => Node("a", "test.source", new JsonObject { ["value"] = value });

    [Fact]
    public async Task Run_LastWidget_ShowsItsResultByItself_AndTheOneBeforeItDoesNot()
    {
        var results = await ResultsAsync(Workflow([Source("hi"), Node("up", "test.upper")], ("a.text", "up.text")));

        Assert.Equal(["up published text \"\": HI"], results);
    }

    [Fact]
    public async Task Run_TurnedOnInTheMiddleAndOffAtTheEnd_FollowsTheChoice()
    {
        var results = await ResultsAsync(Workflow(
            [Source("hi") with { Result = new ResultSettings { Show = true, Name = "Start" } }, Node("up", "test.upper") with { Result = new ResultSettings { Show = false } }],
            ("a.text", "up.text")));

        Assert.Equal(["a published text \"Start\": hi"], results);
    }

    [Fact]
    public async Task Run_WidgetThatPublishes_IsNamedOrTurnedOff_NeverShownTwice()
    {
        var workflow = Workflow([Source("hi"), Node("s", "test.sink")], ("a.text", "s.text"));
        WorkflowDocument With(ResultSettings settings) => workflow with { Widgets = [workflow.Widgets[0], workflow.Widgets[1] with { Result = settings }] };

        Assert.Equal(["s published text \"Result\": hi"], await ResultsAsync(workflow));
        Assert.Equal(["s published text \"Mine\": hi"], await ResultsAsync(With(new ResultSettings { Name = "Mine" })));
        Assert.Empty(await ResultsAsync(With(new ResultSettings { Show = false })));
    }

    [Fact]
    public async Task Run_ReusedStep_ShowsItsResultToo_AndANewNameNeedsNoNewStep()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Source("hi"), Node("up", "test.upper")], ("a.text", "up.text"));
        await harness.RunAsync(workflow, new RunOptions { UseCache = true }, Token);

        var named = workflow with { Widgets = [workflow.Widgets[0], workflow.Widgets[1] with { Result = new ResultSettings { Name = "Shout" } }] };
        var events = await harness.RunAsync(named, new RunOptions { UseCache = true }, Token);

        Assert.True(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "up").FromCache);
        Assert.Contains("up published text \"Shout\": HI", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task Run_IfElse_ShowsOnlyTheBranchTaken_UnderItsName()
    {
        var catalog = new WidgetCatalog([typeof(SourceWidget), typeof(IfElseWidget)]);
        var check = Node("if", IfElseWidget.TypeId, new JsonObject { ["condition"] = "1 < 2" });
        var settings = new ResultSettings { Outputs = new Dictionary<string, string> { ["yes"] = "Approved", ["no"] = "Needs review" } };

        Assert.Equal(["if published text \"Approved\": hi"], await ResultsAsync(Workflow([Source("hi"), check with { Result = settings }], ("a.text", "if.input")), catalog));
        Assert.Equal(["if published text \"\": hi"], await ResultsAsync(Workflow([Source("hi"), check], ("a.text", "if.input")), catalog));
    }

    [Fact]
    public async Task Run_StepInAFrame_ShowsOnlyWhenAsked_OncePerItem_WithItsNumber()
    {
        var catalog = new WidgetCatalog([typeof(SourceWidget), typeof(UpperWidget), typeof(ForEachWidget)]);
        WorkflowDocument Loop(ResultSettings? inside) => Workflow(
            [Source("x\ny"), Node("each", ForEachWidget.TypeId), Node("m", "test.upper") with { Result = inside }, Node("other", "test.upper")],
            ("a.text", "each.list"), ("each.item", "m.text"), ("m.upper", "each.result"), ("each.item", "other.text")) with
        {
            Frames = [new Frame { Id = "f", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["m", "other"] }],
        };

        var byItself = await ResultsAsync(Loop(null), catalog);
        var asked = await ResultsAsync(Loop(new ResultSettings { Show = true, Name = "Item {{index}}" }), catalog);

        Assert.StartsWith("each published text", Assert.Single(byItself), StringComparison.Ordinal);
        Assert.Equal(["m published text \"Item 1\": X", "m published text \"Item 2\": Y"], asked.Take(2));
    }

    [Fact]
    public async Task Run_WidgetThatSetsVariables_NeverShowsByItself()
    {
        var catalog = new WidgetCatalog([typeof(VariablesWidget)]);
        var start = Node("start", VariablesWidget.TypeId, new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "who", ["value"] = "team" }) });

        Assert.Empty(await ResultsAsync(Workflow([start]), catalog));
        Assert.Equal(["start published text \"\": who: team"], await ResultsAsync(Workflow([start with { Result = new ResultSettings { Show = true } }]), catalog));
    }

    // A widget skips the work of an output nothing takes; one that someone asked to see is made.
    [Fact]
    public async Task Run_OutputAskedForAsAResult_IsMadeWithNothingLinked()
    {
        var files = new InMemoryFileStore();
        var file = files.Add("a.md", "Notes");
        var catalog = new WidgetCatalog([typeof(DataSourceWidget)]);
        await using var services = new ServiceCollection()
            .AddSingleton<IFileStore>(files).AddSingleton(new DocumentParserRegistry([new PlainTextDocumentParser()]))
            .AddWidgetService<IFileStore>().AddWidgetService<DocumentParserRegistry>().BuildServiceProvider();
        var node = Node("docs", DataSourceWidget.TypeId, new JsonObject { ["file"] = new JsonObject { ["id"] = file.Id, ["name"] = file.Name } });
        var harness = new EngineHarness(catalog: catalog, services: services);

        Assert.Empty((await harness.RunAsync(Workflow([node]), Token)).OfType<ResultPublished>());
        var shown = await harness.RunAsync(Workflow([node with { Result = new ResultSettings { Show = true } }]), Token);

        Assert.Contains("Notes", Assert.Single(shown.OfType<ResultPublished>()).Value as string, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_PlaceholderNoNamedInputFills_Warns_AndALinkedOneDoesNot()
    {
        var catalog = new WidgetCatalog([typeof(SourceWidget), typeof(BriefWidget)]);
        var brief = Node("b", BriefWidget.TypeId, new JsonObject { ["brief"] = "{who} met {topic} and {input}" }) with
        {
            Version = 2,
            Inputs = new Dictionary<string, InputSettings> { ["input"] = new() { Names = ["who"] } },
        };

        var issue = Assert.Single(new WorkflowValidator(catalog).Validate(WorkflowOf([Source("Ada"), brief], new Link("a.text", "b.input") { Name = "who" })));

        Assert.Equal((IssueCodes.PlaceholderWithoutValue, IssueSeverity.Warning, "widgets[1].properties.brief"), (issue.Code, issue.Severity, issue.Path));
        Assert.Equal("The placeholder {topic} has no value.", issue.Message);
    }

    private static async Task<List<string>> ResultsAsync(WorkflowDocument workflow, WidgetCatalog? catalog = null) =>
        [.. (await new EngineHarness(catalog: catalog).RunAsync(workflow, Token)).OfType<ResultPublished>().Select(EngineHarness.Describe)];
}
