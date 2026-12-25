using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Engine.Tests.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// A widget that asks before it acts (R7.7, DEC-141): only the answer to this very question is a yes, stepping never is,
/// and waiting takes none of the step's time. On a fake clock: no real waits.
/// </summary>
public sealed class ApprovalTests
{
    private readonly FakeTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDocument Asks(int times = 1, params string[] breakpoints) =>
        Workflow([Node("ask", "test.asking", new JsonObject { ["times"] = times }) with { Breakpoints = breakpoints.Length == 0 ? null : breakpoints }]);

    [Fact]
    public async Task Ask_NoControl_HasNobodyToAsk()
    {
        var events = await new EngineHarness().RunAsync(Asks(), Token);

        Assert.Equal("NobodyToAsk", Answer(events));
        Assert.DoesNotContain(events, runEvent => runEvent is ApprovalRequested or ApprovalAnswered);
    }

    [Theory]
    [InlineData(true, "Allowed")]
    [InlineData(false, "Refused")]
    public async Task Ask_Answered_WaitsAndGoesOnWithTheAnswer(bool allow, string expected)
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(), control, asked => Assert.True(control.Answer(asked.Id, allow)));

        Assert.Equal(
            [
                "run of main started", "ask started", "ask call add_note Started: ", "ask asks for add_note: text=hello", $"ask answered: {expected}",
                $"ask call add_note {(allow ? "Succeeded" : "Refused")}: hello", $"ask succeeded: answer={expected}", $"ask published text \"\": {expected}", "run Succeeded",
            ],
            events.Select(EngineHarness.Describe));
        var question = Assert.Single(events.OfType<ApprovalRequested>());
        Assert.Equal(("Adds a note", false, false), (question.Description, question.OnlyReads, question.MayUseNetwork));
        Assert.Null(control.Asking);
    }

    [Fact]
    public async Task Ask_StepAndContinue_AreNoAnswer()
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(), control, asked =>
        {
            Assert.False(control.StepOver());
            Assert.False(control.StepInto());
            Assert.False(control.Continue());
            Assert.Same(asked, control.Asking);
            Assert.Null(control.Paused);
            control.Answer(asked.Id, allow: false);
        });

        Assert.Equal("Refused", Answer(events));
    }

    [Fact]
    public async Task Ask_ContinueAtTheBreakpointBefore_LeavesTheQuestionOpen()
    {
        // The run pauses before the widget, is continued, and then asks: the Continue doesn't carry over.
        using var control = Control(stops: true);
        var harness = new EngineHarness(time: _time);
        var events = new List<RunEvent>();
        await foreach (var runEvent in harness.Runner.RunAsync(Asks(1, "before"), EngineHarness.WorkspaceId, new RunOptions { Control = control }, Token))
        {
            events.Add(runEvent);
            if (runEvent is RunPaused)
            {
                Assert.True(control.Continue());
            }
            else if (runEvent is ApprovalRequested asked)
            {
                Assert.True(control.Answer(asked.Id, allow: false));
            }
        }

        Assert.Equal(["paused at ask before", "ask resumed: Continue"], events.Where(each => each is RunPaused or RunResumed).Select(EngineHarness.Describe));
        Assert.Equal("Refused", Answer(events));
    }

    [Fact]
    public async Task Ask_AnswerToTheLastQuestion_DoesntCountForTheNext()
    {
        using var control = Control();
        string? first = null;

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(2), control, asked =>
        {
            if (first is null)
            {
                first = asked.Id;
                Assert.False(control.Answer("another", allow: true));
                Assert.True(control.Answer(asked.Id, allow: true));
                Assert.False(control.Answer(asked.Id, allow: true));
                return;
            }

            Assert.NotEqual(first, asked.Id);
            Assert.False(control.Answer(first, allow: true));
            Assert.True(control.Answer(asked.Id, allow: false));
        });

        Assert.Equal("Allowed,Refused", Answer(events));
    }

    [Fact]
    public async Task Ask_NoAnswerInThePauseLimit_IsNoAndTheRunGoesOn()
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(), control, _ => _time.Advance(TimeSpan.FromMinutes(15)));

        Assert.Equal("TimedOut", Answer(events));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.False(control.TimedOut);
    }

    [Fact]
    public async Task Ask_Waiting_DoesntUseTheStepsTime()
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(new EngineOptions { WidgetTimeoutSeconds = 5 }, time: _time), Asks(), control, asked =>
        {
            _time.Advance(TimeSpan.FromMinutes(10));
            Assert.True(control.Answer(asked.Id, allow: true));
        });

        Assert.Equal(0, Assert.Single(events.OfType<WidgetSucceeded>()).ElapsedMilliseconds);
        Assert.Equal("Allowed", Answer(events));
    }

    [Fact]
    public async Task Ask_Stop_EndsTheRunWithoutAYes()
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(), control, asked =>
        {
            control.Stop();
            Assert.False(control.Answer(asked.Id, allow: true));
        });

        Assert.Equal(RunStatus.Cancelled, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.DoesNotContain(events, runEvent => runEvent is WidgetSucceeded or ApprovalAnswered);
    }

    [Fact]
    public async Task Ask_ControlOnlyForQuestions_NeverPausesAtBreakpointsAndReusesSteps()
    {
        using var control = Control();
        var harness = new EngineHarness(time: _time);
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = "note" }) with { Breakpoints = ["before"] }, Node("ask", "test.asking")], ("a.text", "ask.text"));
        await harness.RunAsync(workflow, Token);

        var events = await DriveAsync(harness, workflow with { Widgets = [workflow.Widgets[0], Node("ask", "test.asking", new JsonObject { ["times"] = 2 })] }, control, asked => control.Answer(asked.Id, allow: true));

        Assert.DoesNotContain(events, runEvent => runEvent is RunPaused);
        Assert.True(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "a").FromCache);
        Assert.Equal("Allowed,Allowed", Answer(events));
    }

    [Fact]
    public async Task Ask_InputsHoldAKeyOfTheRun_IsRefusedWithoutAskingAndTheKeyShowsNowhere()
    {
        const string key = "sk-live-0123456789";
        var services = new ServiceCollection().AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>().AddSingleton<IWorkspaceReferences>(new OneKey(key)).BuildServiceProvider();
        using var control = Control();

        var events = await DriveAsync(
            new EngineHarness(services: services, time: _time),
            Workflow([Node("ask", "test.asking", new JsonObject { ["token"] = "$api:Key" })]),
            control,
            _ => Assert.Fail("It must not ask."));

        Assert.Equal("NotShowable", Answer(events));
        Assert.All(events.OfType<ToolCallReported>(), reported => Assert.DoesNotContain(key, reported.Call.Result + string.Concat(reported.Call.Inputs.Values), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReportToolCall_LongText_IsCutToAPreview()
    {
        using var control = Control();
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = new string('x', 5000) }), Node("ask", "test.asking")], ("a.text", "ask.text"));

        var events = await DriveAsync(new EngineHarness(new EngineOptions { MaxPreviewLength = 100 }, time: _time), workflow, control, asked =>
        {
            // The question shows every character; only the terminal's line is cut.
            Assert.Equal(5000, asked.Inputs["text"].Length);
            control.Answer(asked.Id, allow: true);
        });

        Assert.All(events.OfType<ToolCallReported>(), reported => Assert.InRange((reported.Call.Result ?? string.Empty).Length + reported.Call.Inputs.Values.Sum(value => value.Length), 1, 110));
    }

    [Fact]
    public async Task ReportToolCall_ConfidentialText_IsMaskedButTheQuestionIsWhole()
    {
        var stores = new MemoryStores(_time) { Label = Sensitivity.Confidential };
        stores.Write("a.txt", "alpha");
        var artifacts = new MemoryArtifacts();
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
            .AddSingleton<IDocumentStores>(stores).AddWidgetService<IDocumentStores>()
            .AddSingleton<IArtifactWorkspace>(artifacts).AddSingleton<ISourceFingerprints>(artifacts).AddSingleton<ISourceTags>(new NoTags())
            .BuildServiceProvider();
        using var control = Control();
        var workflow = Workflow([Node("r", "test.file-reader"), Node("ask", "test.asking")], ("r.text", "ask.text"));

        var events = await DriveAsync(new EngineHarness(services: services, time: _time), workflow, control, asked =>
        {
            Assert.Contains("alpha", asked.Inputs["text"], StringComparison.Ordinal);
            control.Answer(asked.Id, allow: true);
        }, new RunOptions { Project = new RunProject("p1", "Reports", "main") });

        var reported = events.OfType<ToolCallReported>().Select(each => each.Call).ToList();
        Assert.Equal([SensitivityHints.Mask, SensitivityHints.Mask], [reported[0].Inputs["text"], reported[1].Result!]);
    }

    [Theory]
    [InlineData(null, 5, 600, "600 seconds")]
    [InlineData(30, 5, 600, "30 seconds")]
    [InlineData(null, 900, 600, "900 seconds")]
    public async Task RunAsync_WidgetThatListsTools_HasItsOwnTimeLimit(int? project, int widget, int loop, string expected)
    {
        // DEC-142: a loop asks the model many times in one step; a project can only lower the limit.
        var harness = new EngineHarness(new EngineOptions { WidgetTimeoutSeconds = widget, ToolLoopTimeoutSeconds = loop }, time: _time);
        await using var events = harness.Runner.RunAsync(
            Workflow([Node("w", "test.waiting-tools", new JsonObject { ["tools"] = new JsonArray("find_order") })]),
            EngineHarness.WorkspaceId, new RunOptions { WidgetTimeoutSeconds = project }, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        _time.Advance(TimeSpan.FromSeconds(Math.Min(project ?? 900, Math.Max(widget, loop))));

        Assert.True(await next);
        Assert.Equal($"Waiting Tools didn't finish within {expected}.", Assert.IsType<WidgetFailed>(events.Current).Message);
    }

    [Fact]
    public async Task RunAsync_WidgetWithAnEmptyList_KeepsTheTimeOfAnyWidget()
    {
        var harness = new EngineHarness(new EngineOptions { WidgetTimeoutSeconds = 5 }, time: _time);
        await using var events = harness.Runner.RunAsync(Workflow([Node("w", "test.waiting-tools")]), EngineHarness.WorkspaceId, RunOptions.Default, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.True(await next);
        Assert.Contains("within 5 seconds", Assert.IsType<WidgetFailed>(events.Current).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ask_NobodyAnsweredBefore_IsNoAtOnce()
    {
        // A loop over many items must not wait the limit out for each.
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(3), control, _ => _time.Advance(TimeSpan.FromMinutes(15)));

        Assert.Single(events.OfType<ApprovalRequested>());
        Assert.Equal("TimedOut,TimedOut,TimedOut", Answer(events));
    }

    [Fact]
    public async Task ReportToolCall_FarMoreThanABudgetAllows_IsCappedWithOneWarning()
    {
        using var control = Control();

        var events = await DriveAsync(new EngineHarness(time: _time), Asks(RunWidgetContext.MaxToolCallReports), control, asked => control.Answer(asked.Id, allow: true));

        Assert.Equal(RunWidgetContext.MaxToolCallReports, events.OfType<ToolCallReported>().Count());
        Assert.Single(events.OfType<TraceRaised>(), trace => trace.Entry.Message.Contains("more tool calls than are shown", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "tools": ["find_order"] }""", true)]
    [InlineData("""{ "tools": [] }""", false)]
    [InlineData("{}", false)]
    public void MayAsk_OnlyWithAListedTool(string properties, bool expected) =>
        Assert.Equal(expected, WidgetDescriptor.Create<WaitingToolsWidget>().MayAsk(JsonNode.Parse(properties)!.AsObject()));

    private RunControl Control(bool stops = false) => new(_time, TimeSpan.FromMinutes(15)) { StopsAtBreakpoints = stops };

    private static string? Answer(List<RunEvent> events) =>
        events.OfType<WidgetSucceeded>().SingleOrDefault(step => step.WidgetId == "ask")?.Outputs.Single().Text;

    private static async Task<List<RunEvent>> DriveAsync(EngineHarness harness, WorkflowDocument workflow, RunControl control, Action<ApprovalRequested> answer, RunOptions? options = null)
    {
        var events = new List<RunEvent>();
        await foreach (var runEvent in harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, (options ?? RunOptions.Default) with { Control = control }, Token))
        {
            events.Add(runEvent);
            if (runEvent is ApprovalRequested asked)
            {
                Assert.Same(asked, control.Asking);
                answer(asked);
            }
        }

        return events;
    }

    private sealed class OneKey(string key) : IWorkspaceReferences
    {
        public Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken) => Task.FromResult(ApiKeyGrant.Granted(key));

        public Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class NoTags : ISourceTags
    {
        public Task<string> StampAsync(string workspaceId, string store, string path, CancellationToken cancellationToken) => Task.FromResult(string.Empty);
    }
}
