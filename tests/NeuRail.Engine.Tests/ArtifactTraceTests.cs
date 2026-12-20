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
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton<IArtifactWorkspace>(_artifacts)
            .AddSingleton<ISourceFingerprints>(_artifacts)
            .BuildServiceProvider();
        _harness = new EngineHarness(services: services, time: _time);
    }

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
    public async Task RunAsync_StepKeepsNothing_TracesNoArtifactLine()
    {
        var events = await _harness.RunAsync(Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" })]), Cached, Token);

        Assert.DoesNotContain(events.OfType<TraceRaised>(), trace => trace.Entry.Details?.Keys.Any(key => key.StartsWith(ArtifactTrace.Prefix, StringComparison.Ordinal)) == true);
    }

    [Fact]
    public async Task RunAsync_CorrectionsChanged_KeepTheWidgetsArtifacts()
    {
        var correction = new Override("drawing", "value", OverrideAction.Confirm, ArtifactHash.OfText("hi"));
        await _harness.RunAsync(Drawing(), Cached with { UseCache = false }, Token);

        var second = await _harness.RunAsync(Drawing(new JsonObject { ["overrides"] = new JsonArray(correction.ToJson()) }), Cached with { UseCache = false }, Token);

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
