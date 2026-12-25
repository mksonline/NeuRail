using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Engine.Tests.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>A frame whose owner calls its helpers one at a time from inside its own step (R7.10, DEC-145).</summary>
public sealed class CallingFrameTests
{
    private static readonly WidgetCatalog Catalog = new([typeof(LeadSampleWidget), typeof(HelperSampleWidget), typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget), typeof(FileReaderWidget)]);

    private readonly FakeTimeProvider _time = new();
    private readonly LeadProbe _probe = new();
    private readonly MemoryStores _stores;

    public CallingFrameTests()
    {
        _stores = new MemoryStores(_time);
        _stores.Write("a.txt", "alpha");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private EngineHarness Harness(EngineOptions? options = null) => new(options, Catalog, new ServiceCollection()
        .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
        .AddSingleton<IDocumentStores>(_stores).AddWidgetService<IDocumentStores>()
        .AddSingleton(_probe).AddWidgetService<LeadProbe>()
        .BuildServiceProvider(), _time);

    // A lead with helpers a and b; both have their two links.
    private static WorkflowDocument Lead(string script, JsonObject? a = null, JsonObject? b = null, JsonObject? lead = null)
    {
        lead ??= [];
        lead["script"] = script;
        return Workflow(
            [Node("lead", "test.lead", lead), Node("a", "test.helper", a), Node("b", "test.helper", b)],
            ("lead.toHelpers", "a.task"), ("lead.toHelpers", "b.task"), ("a.answer", "lead.fromHelpers"), ("b.answer", "lead.fromHelpers"))
            with
        { Frames = [Frame("lead", "a", "b")] };
    }

    private static Frame Frame(string owner, params string[] members) =>
        new() { Id = "f", Owner = owner, Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = members };

    private static JsonObject Does(HelperDoes does) => new() { ["does"] = does.ToString() };

    private static string Output(IEnumerable<RunEvent> events, string widgetId, string portId = "answer") =>
        events.OfType<WidgetSucceeded>().Last(step => step.WidgetId == widgetId).Outputs.Single(output => output.PortId == portId).Text;

    [Fact]
    public async Task Ask_OneOfTwo_RunsOnlyThatOneInsideTheOwnersStep()
    {
        var events = await Harness().RunAsync(Lead("b|look\nb|look again"), Token);

        Assert.Equal(
            [
                "run of main started", "lead started",
                "f item 0 started", "b started", "b succeeded: answer=b did look (unknown)", "f item 0 Succeeded",
                "f item 1 started", "b started", "b succeeded: answer=b did look again (unknown)", "f item 1 Succeeded",
                "a not taken",
                "lead succeeded: answer=b did look (unknown)\nb did look again (unknown)\n4 steps, 14 tokens, labels=unknown,unknown,unknown",
                "lead published text \"\": b did look (unknown)\nb did look again (unknown)\n4 steps, 14 tokens", "run Succeeded",
            ],
            events.Select(EngineHarness.Describe));
        Assert.Equal(["b", "b"], events.OfType<IterationStarted>().Select(item => item.WidgetId));
    }

    [Fact]
    public async Task Ask_Each_GetsItsOwnAnswerWhateverTheOrderOfTheLinks()
    {
        var events = await Harness().RunAsync(Lead("b|two\na|one"), Token);

        Assert.StartsWith("b did two (unknown)\na did one (unknown)\n", Output(events, "lead"), StringComparison.Ordinal);
        Assert.DoesNotContain(events, runEvent => runEvent is WidgetSkipped);
    }

    [Fact]
    public async Task Ask_HelperFails_TheOwnerIsToldAndGoesOn()
    {
        var events = await Harness().RunAsync(Lead("a|try\nb|then", a: Does(HelperDoes.Fail)), Token);

        Assert.StartsWith("problem: It broke. Mend it.\nb did then (unknown)\n4 steps, 14 tokens", Output(events, "lead"), StringComparison.Ordinal);
        Assert.Contains(events, runEvent => runEvent is WidgetFailed { WidgetId: "a" });
        var warning = Assert.Single(events.OfType<IssueRaised>());
        Assert.Equal(("lead", IssueCodes.SourceFailedContinued, IssueSeverity.Warning), (warning.WidgetId, warning.Issue.Code, warning.Issue.Severity));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Ask_HelperFailsAndTheInputSaysContinue_IsAFailedTaskAllTheSame()
    {
        var workflow = Lead("a|try", a: Does(HelperDoes.Fail));
        var lead = workflow.Widgets[0] with { Inputs = new Dictionary<string, InputSettings> { ["fromHelpers"] = new() { IfSourceFails = SourceFailure.Continue } } };

        var events = await Harness().RunAsync(workflow with { Widgets = [lead, .. workflow.Widgets.Skip(1)] }, Token);

        Assert.StartsWith("problem: It broke. Mend it.", Output(events, "lead"), StringComparison.Ordinal);
        Assert.Equal(RunStatus.Failed, Assert.Single(events.OfType<IterationCompleted>()).Status);
        Assert.Contains(events, runEvent => runEvent is IssueRaised { WidgetId: "lead", Issue.Code: IssueCodes.SourceFailedContinued });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wait_EndsInsideAHelper_EndsTheRunAsForAnyStep(bool stopsAtAQuestion)
    {
        // Stop while a helper's question waits cancels; the pause limit at a breakpoint before a helper fails the run.
        using var control = new RunControl(_time, TimeSpan.FromMinutes(30)) { StopsAtBreakpoints = !stopsAtAQuestion };
        var workflow = Lead("a|x\nb|y", Does(HelperDoes.Ask));
        workflow = workflow with { Widgets = [.. workflow.Widgets.Select(node => node.Id == "a" ? node with { Breakpoints = ["before"] } : node)] };

        var events = await DriveAsync(workflow, control, runEvent =>
        {
            if (runEvent is ApprovalRequested)
            {
                control.Stop();
            }
            else if (runEvent is RunPaused)
            {
                _time.Advance(TimeSpan.FromMinutes(30));
            }
        });

        Assert.Equal(stopsAtAQuestion ? RunStatus.Cancelled : RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.DoesNotContain(events, runEvent => runEvent is WidgetStarted { WidgetId: "b" } or WidgetSucceeded);
    }

    [Fact]
    public async Task Ask_HelpersTime_IsNotTheOwners()
    {
        // 100 seconds in each helper and 30 of the lead's own: past 120 together, but each within its limit.
        var options = new EngineOptions { ToolLoopTimeoutSeconds = 120 };

        var events = await Harness(options).RunAsync(Lead("a|x\nb|y", new JsonObject { ["seconds"] = 100 }, new JsonObject { ["seconds"] = 100 }, new JsonObject { ["thinks"] = 30 }), Token);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Equal((100_000, 60_000), (Elapsed("a"), Elapsed("lead")));
        long Elapsed(string id) => events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == id).ElapsedMilliseconds;
    }

    [Fact]
    public async Task Ask_HelperOutOfTime_FailsTheHelperOnly()
    {
        var events = await Harness().RunAsync(Lead("a|x\nb|y", new JsonObject { ["seconds"] = 121 }), Token);

        Assert.Contains("didn't finish within 120 seconds", Output(events, "lead"), StringComparison.Ordinal);
        Assert.Contains("b did y", Output(events, "lead"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 350, true)] // 2 × 350 of its own: past the 600 of a loop
    [InlineData(null, 290, false)]
    [InlineData(900, 350, false)] // its type's own number (DEC-143)
    public async Task Owner_HasTheTimeOfALoop_OrItsTypesOwn(int? ofItsType, int thinks, bool fails)
    {
        var options = ofItsType is { } seconds ? new EngineOptions { WidgetTimeouts = new Dictionary<string, int> { ["test.lead"] = seconds } } : new EngineOptions();

        var events = await Harness(options).RunAsync(Lead("a|x\nb|y", new JsonObject { ["seconds"] = 100 }, lead: new JsonObject { ["thinks"] = thinks }), Token);

        Assert.Equal(fails, events.OfType<WidgetFailed>().Any(failed => failed.WidgetId == "lead" && failed.Message.Contains("within 600 seconds", StringComparison.Ordinal)));
        Assert.Equal(fails ? RunStatus.Failed : RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Ask_TwoAtOnce_TheSecondIsRefused()
    {
        var events = await Harness().RunAsync(Lead("a|x\nb|y", lead: new JsonObject { ["atOnce"] = true }), Token);

        Assert.Equal("a did x (unknown) / One helper works at a time.", Output(events, "lead"));
    }

    [Fact]
    public async Task Ask_AfterTheStep_OrAWidgetOutsideTheFrame_IsRefused()
    {
        var workflow = Lead("a|x");
        workflow = workflow with { Widgets = [.. workflow.Widgets, Node("outside", "test.source")] };

        await Harness().RunAsync(workflow, Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _probe.Helpers!.AskAsync("a", "again", new CallBudget(1, 1), Token));
        await Assert.ThrowsAsync<ArgumentException>(() => _probe.Helpers!.AskAsync("outside", "x", new CallBudget(1, 1), Token));
        Assert.Equal(["a", "b"], _probe.Helpers!.All.Select(helper => helper.Id));
    }

    [Fact]
    public async Task Ask_ReferencesInATask_StayText()
    {
        var events = await Harness().RunAsync(Lead("a|send @api:Bank and @var:Name"), Token);

        Assert.StartsWith("a did send $api:Bank and $var:Name (unknown)", Output(events, "lead"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ask_Twice_NeverReusesAHelpersStep()
    {
        var harness = Harness();
        var options = new RunOptions { UseCache = true };
        await harness.RunAsync(Lead("a|x"), options, Token);

        var second = await harness.RunAsync(Lead("a|x"), options, Token);

        Assert.All(second.OfType<WidgetSucceeded>(), step => Assert.Equal((false, StepWhyKind.NotCacheable), (step.FromCache, step.Why!.Kind)));
    }

    [Theory]
    [InlineData(1, 10_000, "1 tasks for one frame")]
    [InlineData(1000, 2, "2 steps")]
    public async Task Ask_PastTheRunsLimits_IsRefused(int items, int widgetRuns, string expected)
    {
        var events = await Harness(new EngineOptions { MaxItemsPerFrame = items, MaxWidgetRunsPerRun = widgetRuns }).RunAsync(Lead("a|x\nb|y"), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal(("lead", IssueCodes.TooManyItems), (failed.WidgetId, failed.Code));
        Assert.Contains(expected, failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Label_OfAHelper_ReachesTheOwnerBeforeItGoesOnAndTheNextHelper()
    {
        _stores.Label = Sensitivity.Confidential;

        var events = await Harness().RunAsync(Lead("b|first\na|read\nb|then", a: Does(HelperDoes.ReadStore)), Token);

        Assert.Equal("unknown,unknown,Confidential,Confidential", Output(events, "lead", "labels"));
        Assert.StartsWith("b did first (unknown)\na did read (Confidential)\nb did then (Confidential)", Output(events, "lead"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Label_OfTheOwner_ReachesAHelper()
    {
        _stores.Label = Sensitivity.Confidential;
        var workflow = Lead("a|x");
        workflow = workflow with { Widgets = [.. workflow.Widgets, Node("r", "test.file-reader")], Links = [.. workflow.Links, new Link("r.text", "lead.task")] };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.StartsWith("a did x (Confidential)", Output(events, "lead"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Label_OfAHelperThatFailed_ReachesTheOwnerToo()
    {
        // Its context was Confidential, and its problem may say something of it.
        _stores.Label = Sensitivity.Confidential;
        var workflow = Lead("a|x", Does(HelperDoes.Fail));
        workflow = workflow with { Widgets = [.. workflow.Widgets, Node("r", "test.file-reader")], Links = [.. workflow.Links, new Link("r.text", "a.context")] };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.Equal("Confidential", Output(events, "lead", "labels").Split(',')[^1]);
    }

    private async Task<List<RunEvent>> DriveAsync(WorkflowDocument workflow, RunControl control, Action<RunEvent> on, CancellationToken? token = null)
    {
        var events = new List<RunEvent>();
        await foreach (var runEvent in Harness().Runner.RunAsync(workflow, EngineHarness.WorkspaceId, RunOptions.Default with { Control = control }, token ?? Token))
        {
            events.Add(runEvent);
            on(runEvent);
        }

        return events;
    }

    [Fact]
    public async Task Approval_InAHelper_AsksInTheHelpersNameAndStopsBothClocks()
    {
        using var control = new RunControl(_time, TimeSpan.FromMinutes(30)) { StopsAtBreakpoints = false };

        var events = await DriveAsync(Lead("b|x\na|hello", a: Does(HelperDoes.Ask)), control, runEvent =>
        {
            if (runEvent is ApprovalRequested asked)
            {
                _time.Advance(TimeSpan.FromMinutes(20));
                Assert.True(control.Answer(asked.Id, allow: true));
            }
        });

        var question = Assert.Single(events.OfType<ApprovalRequested>());
        Assert.Equal(("a", 1, "hello"), (question.WidgetId, question.Item, question.Inputs["text"]));
        Assert.Contains("Allowed", Output(events, "lead"), StringComparison.Ordinal);
        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.Equal(0, step.ElapsedMilliseconds));
    }

    [Fact]
    public async Task Breakpoint_BeforeAHelper_StepsAndTakesEditsForThisTaskOn()
    {
        using var control = new RunControl(_time, TimeSpan.FromMinutes(30));
        var workflow = Lead("a|x\nb|y\na|z");
        workflow = workflow with { Widgets = [.. workflow.Widgets.Select(node => node.Id == "a" ? node with { Breakpoints = ["before"] } : node)] };
        var pauses = new List<string>();

        var events = await DriveAsync(workflow, control, runEvent =>
        {
            if (runEvent is RunPaused paused)
            {
                pauses.Add($"{paused.WidgetId}{paused.Item}");
                _time.Advance(TimeSpan.FromMinutes(20));
                Assert.True(pauses.Count switch
                {
                    1 => control.StepOver(),
                    2 => control.Continue(new JsonObject { ["does"] = "Fail" }, out _),
                    _ => control.Continue(),
                });
            }
        });

        // Step over stops before the next helper, b; its edits count from this task on.
        Assert.Equal(["a0", "b1", "a2"], pauses);
        Assert.StartsWith("a did x (unknown)\nproblem: It broke. Mend it.\na did z (unknown)", Output(events, "lead"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_WhileAHelperWorks_EndsTheRunAsCancelled(bool byControl)
    {
        using var control = new RunControl(_time, TimeSpan.FromMinutes(30));
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var events = await DriveAsync(Lead("a|x\nb|y", Does(HelperDoes.Hang)), control, runEvent =>
        {
            if (runEvent is WidgetStarted { WidgetId: "a" })
            {
                if (byControl)
                {
                    control.Stop();
                }
                else
                {
                    closing.Cancel();
                }
            }
        }, closing.Token);

        Assert.Equal(["run of main started", "lead started", "f item 0 started", "a started", "f item 0 Cancelled", "run Cancelled"], events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task Target_AHelper_RunsTheWholeLead()
    {
        var events = await Harness().RunAsync(Lead("b|x"), new RunOptions { TargetWidgetId = "a" }, Token);

        Assert.Contains(events, runEvent => runEvent is WidgetSucceeded { WidgetId: "lead" });
    }

    [Fact]
    public async Task Owner_NotTaken_SkipsItsHelpers()
    {
        var workflow = Lead("a|x");
        workflow = workflow with { Widgets = [.. workflow.Widgets, Node("bad", "test.helper", Does(HelperDoes.Fail)), Node("s", "test.source")], Links = [.. workflow.Links, new Link("s.text", "bad.task"), new Link("bad.answer", "lead.task")] };

        var events = await Harness().RunAsync(workflow, Token);

        Assert.DoesNotContain(events, runEvent => runEvent is WidgetStarted { WidgetId: "lead" or "a" });
    }

    public static TheoryData<string, string, string> BadFrames => new()
    {
        { "stranger", "widgets[3]", "can't be a helper of" },
        { "no-task", "widgets[1]", "gets no task from" },
        { "no-answer", "widgets[1]", "can't give its answer to" },
        { "wrong-input", "widgets[1]", "gets no task from" },
        { "linked", "links[4]", "helpers work one at a time" },
        { "empty", "widgets[0]", "has no helper in its frame" },
        { "many", "widgets[0]", "at most 20" },
        { "no-purpose", "widgets[1].properties.purpose", "doesn't know what" },
    };

    [Theory]
    [MemberData(nameof(BadFrames))]
    public void Check_FrameThatDoesntFit_IsFch4010WithItsPlace(string what, string path, string message)
    {
        var good = Lead("a|x");
        var workflow = what switch
        {
            "stranger" => good with { Widgets = [.. good.Widgets, Node("u", "test.source")], Frames = [Frame("lead", "a", "b", "u")] },
            "no-task" => good with { Links = [.. good.Links.Where(link => link.To != "a.task")] },
            "no-answer" => good with { Links = [.. good.Links.Where(link => link.From != "a.answer")] },
            "wrong-input" => good with { Links = [.. good.Links.Where(link => link.To != "a.task"), new Link("lead.toHelpers", "a.context")] },
            "linked" => good with { Links = [.. good.Links, new Link("a.answer", "b.context")] },
            "empty" => Workflow([Node("lead", "test.lead")]) with { Frames = [Frame("lead")] },
            "many" => Many(21),
            _ => Lead("a|x", new JsonObject { ["purpose"] = " " }),
        };

        var issues = new WorkflowValidator(Catalog).Validate(workflow).Where(issue => issue.Code == IssueCodes.InvalidFrame);

        var issue = Assert.Single(issues);
        Assert.Equal((path, what == "no-purpose" ? IssueSeverity.Warning : IssueSeverity.Error), (issue.Path, issue.Severity));
        Assert.Contains(message, issue.Message, StringComparison.Ordinal);
    }

    private static WorkflowDocument Many(int count)
    {
        var ids = Enumerable.Range(1, count).Select(i => $"h{i}").ToArray();
        return Workflow([Node("lead", "test.lead"), .. ids.Select(id => Node(id, "test.helper"))], [.. ids.Select(id => ("lead.toHelpers", $"{id}.task")), .. ids.Select(id => ($"{id}.answer", "lead.fromHelpers"))])
            with
        { Frames = [Frame("lead", ids)] };
    }

    [Fact]
    public void Check_GoodFrame_HasNothingToSay() => Assert.Empty(new WorkflowValidator(Catalog).Validate(Lead("a|x")));
}
