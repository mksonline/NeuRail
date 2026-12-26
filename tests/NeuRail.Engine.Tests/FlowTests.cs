using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.Widgets.Flow;
using NeuRail.Widgets.Inputs;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Branches, "not taken" skips, run inputs and frames (R2.15–R2.17, DEC-074).</summary>
public sealed class FlowTests
{
    private static readonly WidgetCatalog FlowCatalog = new(
    [
        typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget), typeof(JoinWidget), typeof(RejectWidget), typeof(TableWidget),
        typeof(IfElseWidget), typeof(ForEachWidget), typeof(VariablesWidget), typeof(QueryWidget),
    ]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static EngineHarness Harness(EngineOptions? options = null) => new(options, FlowCatalog);

    private static WidgetNode If(string id, string condition) => Node(id, IfElseWidget.TypeId, new JsonObject { ["condition"] = condition });

    // A step that shows its own result under a name (R9.4), as an End did before it.
    private static WidgetNode Shows(string id, string name) => Node(id, "test.upper") with { Result = new ResultSettings { Name = name } };

    private static WidgetNode Source(string id, string value) => Node(id, "test.source", new JsonObject { ["value"] = value });

    [Theory]
    [InlineData("1 < 2", "y", "n")]
    [InlineData("1 > 2", "n", "y")]
    public async Task IfElse_TakesOneExit_SkipsTheOtherAsNotTaken(string condition, string taken, string notTaken)
    {
        var workflow = Workflow(
            [Source("a", "hi"), If("if", condition), Node("y", "test.upper"), Node("n", "test.upper"), Node("ys", "test.sink"), Node("ns", "test.sink")],
            ("a.text", "if.input"), ("if.yes", "y.text"), ("if.no", "n.text"), ("y.upper", "ys.text"), ("n.upper", "ns.text"));

        var events = await Harness().RunAsync(workflow, Token);

        var described = events.Select(EngineHarness.Describe).ToList();
        Assert.Contains($"{taken} succeeded: upper=HI", described);
        Assert.Contains($"{notTaken} not taken", described);
        Assert.Contains($"{notTaken}s not taken", described);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task IfElse_BothExitsIntoOneWidget_MergeRunsWithTheTakenLink()
    {
        var workflow = Workflow(
            [Source("a", "hi"), If("if", "true"), Node("y", "test.upper"), Node("m", "test.join"), Node("s", "test.sink")],
            ("a.text", "if.input"), ("if.yes", "y.text"), ("if.no", "m.parts"), ("y.upper", "m.parts"), ("m.text", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains("s published text \"Result\": HI", events.Select(EngineHarness.Describe));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task NotTaken_RequiredInputOnlyFromNotTakenBranch_SkipsEvenWithOtherLinks()
    {
        // m's required Text comes only from the No exit; its optional link from a is taken, but that isn't enough.
        var workflow = Workflow(
            [Source("a", "hi"), If("if", "true"), Node("r", "test.reject")],
            ("a.text", "if.input"), ("if.no", "r.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains("r not taken", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task NotTaken_FailedSourceStillBlocks_AndFailsTheRun()
    {
        var workflow = Workflow(
            [Source("a", "bad"), Node("r", "test.reject"), If("if", "true"), Node("s", "test.sink")],
            ("a.text", "r.text"), ("r.text", "if.input"), ("if.yes", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.DoesNotContain(events, runEvent => runEvent is WidgetSkipped { Kind: SkipKind.NotTaken });
    }

    [Fact]
    public async Task IfElse_ConditionNotTrueOrFalse_Fails()
    {
        var workflow = Workflow([If("if", "1 + 1"), Node("s", "test.sink")], ("if.yes", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains("if failed: The condition gave \"2\", not true or false.", events.Select(EngineHarness.Describe));
        // R7.12, DEC-157: the failure names the condition, so a click on it opens that field.
        Assert.Equal("condition", Assert.Single(events.OfType<WidgetFailed>()).Property);
    }

    private static WidgetNode Asks(params (string Name, string Type, bool Required, string? Value)[] rows) => Node("start", VariablesWidget.TypeId, new JsonObject
    {
        ["rows"] = new JsonArray([.. rows.Select(row => (JsonNode)new JsonObject { ["name"] = row.Name, ["type"] = row.Type, ["from"] = "run", ["required"] = row.Required, ["value"] = row.Value })]),
    });

    [Fact]
    public async Task Variables_RunInputs_BecomeVariablesBeforeOtherWidgets()
    {
        // Variables is listed last, yet it runs first, so the condition can read its input.
        var start = Asks(("margin", "number", true, null), ("who", "text", false, "team"));
        var workflow = Workflow(
            [If("if", "$var:margin < 0.10"), Shows("review", "Review"), start],
            ("if.yes", "review.text"));

        var events = await Harness().RunAsync(workflow, new RunOptions { Inputs = new Dictionary<string, string> { ["MARGIN"] = "0.05" } }, Token);

        Assert.Equal(["start", "if", "review"], events.OfType<WidgetStarted>().Select(started => started.WidgetId));
        var start1 = events.OfType<WidgetSucceeded>().First();
        Assert.Equal("margin: 0.05\nwho: team", start1.Outputs[0].Text);
        Assert.Contains(events, runEvent => runEvent is ResultPublished { Title: "Review" });
    }

    [Theory]
    [InlineData(null, "margin has no value.")]
    [InlineData("abc", "The value of margin must be a number, written with a dot, such as 0.10.")]
    public async Task Variables_MissingOrWrongInput_Fails(string? value, string message)
    {
        var start = Asks(("margin", "number", true, null));
        var inputs = value is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["margin"] = value };

        var events = await Harness().RunAsync(Workflow([start]), new RunOptions { Inputs = inputs }, Token);

        Assert.Contains($"start failed: {message}", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task Variables_WithTheStepCache_RunsAgainForNewInputs()
    {
        // Security review (M11.1): a cached Variables wouldn't set its variables, and its key holds no run input.
        var start = Asks(("margin", "number", true, null));
        var workflow = Workflow(
            [start, If("if", "$var:margin < 0.10"), Shows("review", "Review")],
            ("if.yes", "review.text"));
        var harness = Harness();

        await harness.RunAsync(workflow, new RunOptions { UseCache = true, Inputs = new Dictionary<string, string> { ["margin"] = "0.05" } }, Token);
        var second = await harness.RunAsync(workflow, new RunOptions { UseCache = true, Inputs = new Dictionary<string, string> { ["margin"] = "0.25" } }, Token);

        Assert.False(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "start").FromCache);
        Assert.Contains("review not taken", second.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task ShownResults_Several_EachPublishesUnderItsName()
    {
        var workflow = Workflow(
            [Source("a", "x"), Shows("e1", "First"), Shows("e2", "Second")],
            ("a.text", "e1.text"), ("a.text", "e2.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal(["First", "Second"], events.OfType<ResultPublished>().Select(result => result.Title));
    }

    private static WorkflowDocument Loop(string list, bool continueOnFailure = false, string member = "test.upper", string memberPort = "upper") => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Source("list", list),
            Node("each", ForEachWidget.TypeId, new JsonObject { ["continueOnFailure"] = continueOnFailure }),
            Node("m", member),
            Node("s", "test.sink"),
        ],
        Links =
        [
            new Link("list.text", "each.list"),
            new Link("each.item", "m.text"),
            new Link($"m.{memberPort}", "each.result"),
            new Link("each.results", "s.text"),
        ],
        Frames = [new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(300, 200), Widgets = ["m"] }],
    };

    [Fact]
    public async Task ForEach_RunsTheFramePerItem_AndCollectsTheResults()
    {
        var events = await Harness().RunAsync(Loop("a\nb"), Token);

        Assert.Equal(
            [
                "run of main started",
                "list started", "list succeeded: text=a\nb",
                "each started",
                "f item 0 started", "m started", "m succeeded: upper=A", "f item 0 Succeeded",
                "f item 1 started", "m started", "m succeeded: upper=B", "f item 1 Succeeded",
            ],
            events.Take(12).Select(EngineHarness.Describe));
        var results = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "each");
        Assert.Contains("| 1 | yes | A |", results.Outputs.Single(output => output.PortId == "results").Text, StringComparison.Ordinal);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task ForEach_ItemInExpressionsAndText_ReadsTheCurrentItem()
    {
        var workflow = Loop("x\ny") with
        {
            Widgets =
            [
                Source("list", "x\ny"),
                Node("each", ForEachWidget.TypeId),
                Node("m", "test.source", new JsonObject { ["value"] = "{{index}}: {{item}}" }),
                Node("s", "test.sink"),
            ],
            Links = [new Link("list.text", "each.list"), new Link("m.text", "each.result"), new Link("each.results", "s.text")],
        };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal(["1: x", "2: y"], events.OfType<WidgetSucceeded>().Where(step => step.WidgetId == "m").Select(step => step.Outputs[0].Text));
    }

    [Fact]
    public async Task ForEach_ItemInAQuery_IsBoundAsAParameterNeverPasted()
    {
        // The M11.2a demo: For Each over clients into WHERE client = {{item}}; a hostile item stays a value.
        var workflow = Loop("Acme\nx' OR 1=1 --") with
        {
            Widgets =
            [
                Source("list", "Acme\nx' OR 1=1 --"),
                Node("each", ForEachWidget.TypeId),
                Node("m", "test.query", new JsonObject { ["query"] = "SELECT amount FROM Invoices WHERE client = {{item}}" }),
                Node("s", "test.sink"),
            ],
            Links = [new Link("list.text", "each.list"), new Link("m.text", "each.result"), new Link("each.results", "s.text")],
        };

        var events = await Harness().RunAsync(workflow, Token);

        var steps = events.OfType<WidgetSucceeded>().Where(step => step.WidgetId == "m").ToList();
        Assert.Equal(
            ["SELECT amount FROM Invoices WHERE client = @p1 | p1=Acme", "SELECT amount FROM Invoices WHERE client = @p1 | p1=x' OR 1=1 --"],
            steps.Select(step => step.Outputs[0].Text));
        Assert.Equal(new ParameterPreview("@p1", "{{item}}", "x' OR 1=1 --"), Assert.Single(steps[1].Parameters));
    }

    [Fact]
    public async Task Query_VariableFill_IsBoundAndKeysTheStepCache()
    {
        var start = Asks(("client", "text", true, null));
        var workflow = Workflow(
            [start, Node("q", "test.query", new JsonObject { ["query"] = "SELECT a FROM t WHERE client LIKE '%$var:client%'" }), Node("s", "test.sink")],
            ("q.text", "s.text"));
        var harness = Harness();

        await harness.RunAsync(workflow, new RunOptions { UseCache = true, Inputs = new Dictionary<string, string> { ["client"] = "Acme" } }, Token);
        var second = await harness.RunAsync(workflow, new RunOptions { UseCache = true, Inputs = new Dictionary<string, string> { ["client"] = "Globex" } }, Token);

        var step = second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "q");
        Assert.False(step.FromCache);
        Assert.Equal("SELECT a FROM t WHERE client LIKE @p1 | p1=%Globex%", step.Outputs[0].Text);
    }

    [Fact]
    public async Task Query_ItemOutsideAFrame_Fails()
    {
        var workflow = Workflow([Node("q", "test.query", new JsonObject { ["query"] = "SELECT a FROM t WHERE b = {{item}}" }), Node("s", "test.sink")], ("q.text", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains(events, runEvent => runEvent is IssueRaised { WidgetId: "q", Issue.Code: IssueCodes.InvalidPropertyValue });
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Query_FillAsATableName_Fails()
    {
        var workflow = Workflow([Node("q", "test.query", new JsonObject { ["query"] = "SELECT a FROM [$var:table]" }), Node("s", "test.sink")], ("q.text", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains(events, runEvent => runEvent is IssueRaised { WidgetId: "q", Issue.Code: IssueCodes.QueryFillAsName });
    }

    [Fact]
    public async Task Query_WithoutFills_RunsAsWrittenWithNoParameters()
    {
        var workflow = Workflow([Node("q", "test.query", new JsonObject { ["query"] = "SELECT a FROM t" }), Node("s", "test.sink")], ("q.text", "s.text"));

        var events = await Harness().RunAsync(workflow, Token);

        var step = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "q");
        Assert.Equal(("SELECT a FROM t | ", 0), (step.Outputs[0].Text, step.Parameters.Count));
    }

    [Fact]
    public async Task ForEach_ItemHoldsAReference_IsRefused()
    {
        // The item is built at run time ("$" + "api:Key"), so no static check sees the reference.
        var workflow = Loop("unused") with
        {
            Widgets =
            [
                Source("sign", "$"), Source("rest", "api:Key"), Node("join", "test.join"),
                Node("each", ForEachWidget.TypeId), Node("m", "test.source", new JsonObject { ["value"] = "{{item}}" }), Node("s", "test.sink"),
            ],
            Links =
            [
                new Link("sign.text", "join.prefix"), new Link("rest.text", "join.parts"), new Link("join.text", "each.list"),
                new Link("m.text", "each.result"), new Link("each.results", "s.text"),
            ],
        };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains(events, runEvent => runEvent is IssueRaised { WidgetId: "m", Issue.Code: IssueCodes.InvalidPropertyValue });
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task ForEach_ItemFails_StopsTheRun()
    {
        var events = await Harness().RunAsync(Loop("ok\nbad\nlater", member: "test.reject", memberPort: "passed"), Token);

        var described = events.Select(EngineHarness.Describe).ToList();
        Assert.Contains("f item 1 Failed", described);
        Assert.DoesNotContain("f item 2 started", described);
        Assert.Contains("each failed: For Each: item 2 of 3 failed.", described);
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task ForEach_ContinueWhenAnItemFails_RunsTheRestWithAWarning()
    {
        var events = await Harness().RunAsync(Loop("ok\nbad\nlater", continueOnFailure: true, member: "test.reject", memberPort: "passed"), Token);

        var described = events.Select(EngineHarness.Describe).ToList();
        Assert.Contains("f item 2 Succeeded", described);
        Assert.Contains("each FCH4008", described);
        var results = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "each").Outputs.Single(output => output.PortId == "results").Text;
        Assert.Contains("| 2 | no |", results, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForEach_ResultsPastTheOutputLimit_FailTheOwner()
    {
        // Each result (6 characters) fits one output, but two of them don't.
        var workflow = Loop("ab\ncd\nef") with
        {
            Widgets =
            [
                Source("list", "ab\ncd\nef"),
                Node("each", ForEachWidget.TypeId),
                Node("m", "test.source", new JsonObject { ["value"] = "{{item}}{{item}}{{item}}" }),
                Node("s", "test.sink"),
            ],
            Links = [new Link("list.text", "each.list"), new Link("m.text", "each.result"), new Link("each.results", "s.text")],
        };

        var events = await Harness(new EngineOptions { MaxOutputCharacters = 8 }).RunAsync(workflow, Token);

        var described = events.Select(EngineHarness.Describe).ToList();
        Assert.Contains(described, line => line.StartsWith("each failed: For Each: the results of 2 items passed 8 characters", StringComparison.Ordinal));
        Assert.DoesNotContain("f item 2 started", described);
    }

    [Fact]
    public async Task ForEach_TooManyItems_FailsWithFch4009()
    {
        var events = await Harness(new EngineOptions { MaxItemsPerFrame = 2 }).RunAsync(Loop("a\nb\nc"), Token);

        Assert.Contains(events, runEvent => runEvent is IssueRaised { Issue.Code: IssueCodes.TooManyItems });
        Assert.Contains(events, runEvent => runEvent is WidgetFailed { Code: IssueCodes.TooManyItems });
        Assert.DoesNotContain(events, runEvent => runEvent is IterationStarted);
    }

    [Fact]
    public async Task ForEach_TooManyWidgetRuns_FailsWithFch4009()
    {
        var events = await Harness(new EngineOptions { MaxWidgetRunsPerRun = 3 }).RunAsync(Loop("a\nb\nc"), Token);

        Assert.Contains(events, runEvent => runEvent is IssueRaised { Issue.Code: IssueCodes.TooManyItems });
    }

    [Fact]
    public async Task ForEach_StepsCachedPerItem()
    {
        var harness = Harness();
        await harness.RunAsync(Loop("a\na"), Token);

        var again = await harness.RunAsync(Loop("a\na"), Token);

        Assert.Equal([true, true], again.OfType<WidgetSucceeded>().Where(step => step.WidgetId == "m").Select(step => step.FromCache));
        Assert.False(again.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "each").FromCache);
    }

    [Fact]
    public async Task ForEach_NotTaken_SkipsTheWholeFrame()
    {
        var workflow = Loop("a") with
        {
            Widgets = [.. Loop("a").Widgets, If("if", "false")],
            Links = [new Link("list.text", "if.input"), new Link("if.yes", "each.list"), .. Loop("a").Links.Skip(1)],
        };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal(["each not taken", "m not taken", "s not taken"], events.OfType<WidgetSkipped>().Select(EngineHarness.Describe));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task ForEach_TargetInsideTheFrame_RunsTheFrame()
    {
        var events = await Harness().RunAsync(Loop("a"), new RunOptions { TargetWidgetId = "m" }, Token);

        Assert.Equal(["list", "each", "m"], events.OfType<WidgetStarted>().Select(started => started.WidgetId));
    }

    [Fact]
    public async Task ForEach_RowsAndDocuments_GiveOneItemEach()
    {
        var workflow = Loop("unused") with
        {
            Widgets = [Node("t", "test.table"), Node("each", ForEachWidget.TypeId), Node("m", "test.upper"), Node("s", "test.sink")],
            Links = [new Link("t.table", "each.rows"), new Link("each.item", "m.text"), new Link("m.upper", "each.result"), new Link("each.results", "s.text")],
        };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.NotEmpty(events.OfType<IterationStarted>());
        Assert.All(events.OfType<IterationCompleted>(), completed => Assert.Equal(RunStatus.Succeeded, completed.Status));
    }

    [Fact]
    public async Task ForEach_NoListOrTwoLists_Fails()
    {
        var workflow = Loop("a") with { Links = [.. Loop("a").Links.Skip(1)] };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Contains("each failed: For Each has no list.", events.Select(EngineHarness.Describe));
    }

    public static TheoryData<string, Link> BadFrameLinks => new()
    {
        { "inside to outside", new Link("m.upper", "s.text") },
        { "inside into the owner's list", new Link("m.upper", "each.list") },
        { "item to outside", new Link("each.item", "s.text") },
        { "outside into the result", new Link("list.text", "each.result") },
    };

    [Theory]
    [MemberData(nameof(BadFrameLinks))]
    public async Task Frame_LinkThatDoesntFit_IsFch4010(string why, Link link)
    {
        var workflow = Loop("a") with { Links = [.. Loop("a").Links.Where(existing => existing.To != link.To && existing.From != link.From), link] };

        var events = await Harness().RunAsync(workflow, Token);

        var issues = Assert.IsType<RunCompleted>(events[^1]).Issues;
        Assert.True(issues.Any(issue => issue.Code == IssueCodes.InvalidFrame), why);
    }

    [Fact]
    public async Task Frame_LoopBackLink_IsNotACycle()
    {
        var issues = new WorkflowValidator(FlowCatalog).Validate(Loop("a"));

        Assert.DoesNotContain(issues, issue => issue.Code == IssueCodes.Cycle);
        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Frame_OwnerCantRunAFrame_OrMembersUnknownOrOverlapping_AreReported()
    {
        var workflow = Loop("a") with
        {
            Frames =
            [
                new Frame { Id = "f", Owner = "m", Position = default, Size = new CanvasSize(1, 1), Widgets = ["s"] },
                new Frame { Id = "g", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["ghost", "each"] },
                new Frame { Id = "h", Owner = "nobody", Position = default, Size = new CanvasSize(1, 1) },
            ],
        };

        var codes = new WorkflowValidator(FlowCatalog).Validate(workflow).Select(issue => (issue.Code, issue.Path)).ToList();

        Assert.Contains((IssueCodes.InvalidFrame, "frames[0].owner"), codes);
        Assert.Contains((IssueCodes.FrameWidgetUnknown, "frames[1].widgets[0]"), codes);
        Assert.Contains((IssueCodes.FrameOverlap, "frames[1].widgets[1]"), codes);
        Assert.Contains((IssueCodes.FrameWidgetUnknown, "frames[2].owner"), codes);
    }

    [Fact]
    public void Frame_Nested_IsRefused()
    {
        var workflow = Loop("a") with
        {
            Widgets = [.. Loop("a").Widgets, Node("inner", ForEachWidget.TypeId)],
            Frames =
            [
                new Frame { Id = "f", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["m", "inner"] },
                new Frame { Id = "g", Owner = "inner", Position = default, Size = new CanvasSize(1, 1) },
            ],
        };

        var issues = new WorkflowValidator(FlowCatalog).Validate(workflow);

        Assert.Contains(issues, issue => issue.Code == IssueCodes.FrameOverlap && issue.Path == "frames[1].owner");
    }

    [Fact]
    public void Variables_TwoSetOneName_IsFch2010()
    {
        var workflow = Core.Serialization.ProjectSerializer.Read(TestKit.Fixtures.ReadBroken(IssueCodes.DuplicateRunInput)).Project!.Workflows[0];

        var issues = new WorkflowValidator(FlowCatalog).Validate(workflow);

        Assert.Contains(issues, issue => issue.Code == IssueCodes.DuplicateRunInput && issue.Path == "widgets[1].properties.rows");
    }

    [Fact]
    public async Task FlowShapesFixture_RunsDemoStep11()
    {
        var catalog = new WidgetCatalog([typeof(VariablesWidget), typeof(IfElseWidget), typeof(ForEachWidget), typeof(Widgets.Prompts.BriefWidget)]);
        var workflow = Core.Serialization.ProjectSerializer.Read(TestKit.Fixtures.Read(TestKit.Fixtures.FlowShapes)).Project!.Workflows[0];

        var events = await new EngineHarness(catalog: catalog).RunAsync(workflow, Token);

        var review = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal("Review", review.Title);
        Assert.Contains("| 2 | yes | 2. Review Globex, ends 2026-12-31 |", review.Value as string, StringComparison.Ordinal);
        Assert.DoesNotContain(events, runEvent => runEvent is ResultPublished { Title: "Approved" }); // The branch not taken shows none.
        Assert.Equal(3, events.OfType<IterationCompleted>().Count());
    }

    [Fact]
    public void Frame_CycleInside_IsReported()
    {
        var workflow = Loop("a") with
        {
            Widgets = [.. Loop("a").Widgets, Node("m2", "test.upper")],
            Links = [.. Loop("a").Links, new Link("m.upper", "m2.text"), new Link("m2.upper", "m.text")],
            Frames = [new Frame { Id = "f", Owner = "each", Position = default, Size = new CanvasSize(1, 1), Widgets = ["m", "m2"] }],
        };

        var issues = new WorkflowValidator(FlowCatalog).Validate(workflow);

        Assert.Contains(issues, issue => issue.Code == IssueCodes.Cycle);
    }
}
