using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// M12.1b (DEC-093): artifact lines in the run trace, corrections left out of a widget's definition, and a failed step
/// that still raises what it reported and records what it kept.
/// </summary>
public sealed class ArtifactTraceTests
{
    private static readonly RunOptions Cached = new() { UseCache = true, Project = new RunProject("p1", "Reports", "main") };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryArtifacts _artifacts = new();
    private readonly EngineHarness _harness;

    public ArtifactTraceTests()
    {
        _harness = NewStepCache();
    }

    // A runner over the same kept artifacts with a step cache of its own, as after the cache expired.
    private EngineHarness NewStepCache() => new(
        services: new ServiceCollection()
            .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
            .AddSingleton<IArtifactWorkspace>(_artifacts)
            .AddSingleton<ISourceFingerprints>(_artifacts)
            .BuildServiceProvider(),
        time: _time);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDocument Drawing(JsonObject? drawer = null) =>
        Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer", drawer)], ("s.text", "d.source"));

    [Fact]
    public async Task RunAsync_StepKeepsAnArtifact_TracesItsId()
    {
        var events = await _harness.RunAsync(Drawing(), Cached with { UseCache = false }, Token);

        var trace = ArtifactLine(events);
        Assert.Equal("produced 1", trace.Message);
        var produced = Assert.Single(ArtifactTrace.Lines(trace.Details![ArtifactTrace.Produced]));
        Assert.StartsWith("drawing--preview--", produced, StringComparison.Ordinal);
        Assert.False(trace.Details.ContainsKey(ArtifactTrace.Reused));
    }

    [Fact]
    public async Task RunAsync_CacheHit_TracesTheArtifactsAsReused()
    {
        await _harness.RunAsync(Drawing(), Cached, Token);

        var second = await _harness.RunAsync(Drawing(), Cached, Token);

        var trace = ArtifactLine(second);
        Assert.Equal("reused 1", trace.Message);
        Assert.Single(ArtifactTrace.Lines(trace.Details![ArtifactTrace.Reused]));
    }

    [Fact]
    public async Task RunAsync_ReuseOff_RebuildsTheKeptArtifactAndSaysWhy()
    {
        await _harness.RunAsync(Drawing(), Cached, Token);

        var second = await _harness.RunAsync(Drawing(), Cached with { UseCache = false }, Token);

        // The drawer finds nothing by its key, so it draws again; before DEC-107 it said "reused".
        var step = Assert.Single(second.OfType<WidgetSucceeded>(), step => step.WidgetId == "d");
        Assert.Equal("drew hi", Assert.Single(step.Outputs).Text);
        Assert.Equal(StepWhyKind.CacheOff, step.Why!.Kind);
        var trace = ArtifactLine(second);
        Assert.Equal("produced 1", trace.Message);
        Assert.False(trace.Details!.ContainsKey(ArtifactTrace.Reused));
    }

    [Fact]
    public async Task RunAsync_RebuiltArtifact_IsReusedByTheNextRun()
    {
        await _harness.RunAsync(Drawing(), Cached, Token);
        await _harness.RunAsync(Drawing(), Cached with { UseCache = false }, Token);

        var third = await NewStepCache().RunAsync(Drawing(), Cached, Token);

        Assert.Equal("reused <svg>hi</svg>", Assert.Single(Assert.Single(third.OfType<WidgetSucceeded>(), step => step.WidgetId == "d").Outputs).Text);
    }

    [Fact]
    public async Task RunAsync_RunThisStep_RebuildsThatStepsArtifactsAndNoOthers()
    {
        var two = Workflow(
            [Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer"), Node("e", "test.drawer")],
            ("s.text", "d.source"), ("d.text", "e.source"));
        await _harness.RunAsync(two, Cached, Token);

        // With an empty step cache each drawer asks for its kept artifact, so the difference below is the refresh alone.
        var second = await NewStepCache().RunAsync(two, Cached with { TargetWidgetId = "e", TargetMode = RunTargetMode.RunThisStep }, Token);

        var steps = second.OfType<WidgetSucceeded>().ToDictionary(step => step.WidgetId, step => Assert.Single(step.Outputs).Text);
        Assert.Equal("reused <svg>hi</svg>", steps["d"]);
        Assert.StartsWith("drew ", steps["e"], StringComparison.Ordinal);
        Assert.Equal(StepWhyKind.RunThisStep, second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "e").Why!.Kind);
    }

    [Fact]
    public async Task RunAsync_RunToHere_StillReusesTheTargetsArtifacts()
    {
        await _harness.RunAsync(Drawing(), Cached, Token);

        var second = await NewStepCache().RunAsync(Drawing(), Cached with { TargetWidgetId = "d", TargetMode = RunTargetMode.RunToHere }, Token);

        Assert.Equal("reused <svg>hi</svg>", Assert.Single(Assert.Single(second.OfType<WidgetSucceeded>(), step => step.WidgetId == "d").Outputs).Text);
    }

    [Fact]
    public async Task RunAsync_StepKeepsNothing_TracesNoArtifactLine()
    {
        var events = await _harness.RunAsync(Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" })]), Cached, Token);

        Assert.DoesNotContain(events.OfType<TraceRaised>(), trace => trace.Entry.Details?.Keys.Any(key => key.StartsWith(ArtifactTrace.Prefix, StringComparison.Ordinal)) == true);
    }

    [Fact]
    public async Task RunAsync_CorrectionsChanged_KeepTheWidgetsArtifacts()
    {
        var correction = new Override("drawing", "value", OverrideAction.Confirm, ArtifactHash.OfText("hi"));
        await _harness.RunAsync(Drawing(), Cached, Token);

        // Reuse stays on: with it off the kept artifact is rebuilt on purpose (DEC-107). The changed correction alone
        // makes the step run again (the next test), and the artifact is still found.
        var second = await _harness.RunAsync(Drawing(new JsonObject { ["overrides"] = new JsonArray(correction.ToJson()) }), Cached, Token);

        Assert.Equal("reused <svg>hi</svg>", Assert.Single(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "d").Outputs).Text);
        Assert.Single(_artifacts.Puts);
    }

    [Fact]
    public async Task RunAsync_CorrectionsChanged_RunTheStepAgain()
    {
        var correction = new Override("drawing", "value", OverrideAction.Confirm, ArtifactHash.OfText("hi"));
        await _harness.RunAsync(Drawing(), Cached, Token);

        var second = await _harness.RunAsync(Drawing(new JsonObject { ["overrides"] = new JsonArray(correction.ToJson()) }), Cached, Token);

        Assert.False(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "d").FromCache);
    }

    [Fact]
    public async Task RunAsync_StepFails_RaisesWhatItReportedAndRecordsWhatItKept()
    {
        var events = await _harness.RunAsync(Workflow([Node("f", "test.failing-reporter")]), Cached, Token);

        var raised = Assert.Single(events.OfType<IssueRaised>());
        Assert.Equal((IssueCodes.RejectedGuess, IssueSeverity.Error), (raised.Issue.Code, raised.Issue.Severity));
        Assert.Equal("You rejected a guess.", Assert.Single(events.OfType<WidgetFailed>()).Message);
        Assert.Equal([ArtifactRole.Produced], _artifacts.Uses.Select(use => use.Role));
        Assert.Equal("produced 1", ArtifactLine(events).Message);
    }

    private static TraceEntry ArtifactLine(List<RunEvent> events) =>
        Assert.Single(events.OfType<TraceRaised>(), trace => trace.Entry.Kind == TraceKind.Output && (trace.Entry.Details?.Keys.Any(key => key.StartsWith(ArtifactTrace.Prefix, StringComparison.Ordinal)) ?? false)).Entry;
}
