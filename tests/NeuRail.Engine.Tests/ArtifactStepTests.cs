using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// The read-aware step cache and the step-scoped artifact store (DEC-092): a step that reads a store is reused while what
/// it read is unchanged, a write or an unverifiable read is never kept, and artifacts are scoped, budgeted and recorded.
/// </summary>
public sealed class ArtifactStepTests
{
    private static readonly RunOptions Cached = new() { UseCache = true, Project = new RunProject("p1", "Reports", "main") };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryStores _stores;
    private readonly MemoryArtifacts _artifacts = new();
    private readonly EngineHarness _harness;

    private readonly ServiceProvider _services;

    public ArtifactStepTests()
    {
        _stores = new MemoryStores(_time);
        _stores.Write("a.txt", "alpha");
        _services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
            .AddSingleton<IDocumentStores>(_stores).AddWidgetService<IDocumentStores>()
            .AddSingleton<IArtifactWorkspace>(_artifacts)
            .AddSingleton<ISourceFingerprints>(_artifacts)
            .BuildServiceProvider();
        _harness = new EngineHarness(services: _services, time: _time);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDocument Reader { get; } = Workflow([Node("r", "test.file-reader")]);

    [Fact]
    public async Task RunAsync_FileOutput_NamesItsArtifactOnTheStep()
    {
        var events = await _harness.RunAsync(Workflow([Node("f", "test.file-maker")]), Cached, Token);

        var output = Assert.Single(Assert.Single(events.OfType<WidgetSucceeded>()).Outputs);
        Assert.Equal(("file", "q3.pptx (2 bytes)"), (output.DataType, output.Text));
        Assert.True(Guid.TryParse(output.FileId, out _));
        Assert.Equal("Reports/f/", Assert.Single(_artifacts.Puts)[..10]);
    }

    [Fact]
    public async Task RunAsync_TextOutput_HasNoFileId()
    {
        var events = await _harness.RunAsync(Reader, Cached, Token);

        Assert.Null(Assert.Single(Assert.Single(events.OfType<WidgetSucceeded>()).Outputs).FileId);
    }

    [Fact]
    public async Task RunAsync_FileUnchanged_ReusesTheStep()
    {
        await _harness.RunAsync(Reader, Cached, Token);

        var second = await _harness.RunAsync(Reader, Cached, Token);

        var step = Assert.Single(second.OfType<WidgetSucceeded>());
        Assert.True(step.FromCache);
        Assert.Equal(StepWhyKind.CacheHit, step.Why!.Kind);
        Assert.Equal(1, _stores.Opened); // checked by its fingerprint, not read again
        Assert.Equal(1, _artifacts.FingerprintsFound);
    }

    [Fact]
    public async Task RunAsync_FileChanged_RunsAgainAndSaysWhichRead()
    {
        await _harness.RunAsync(Reader, Cached, Token);
        _time.Advance(TimeSpan.FromMinutes(1));
        _stores.Write("a.txt", "beta");

        var second = await _harness.RunAsync(Reader, Cached, Token);

        var step = Assert.Single(second.OfType<WidgetSucceeded>());
        Assert.False(step.FromCache);
        Assert.Equal("beta", Assert.Single(step.Outputs).Text);
        Assert.Equal(StepWhyKind.Changed, step.Why!.Kind);
        Assert.Equal(["read:Docs/a.txt"], step.Why.Changed);
    }

    [Fact]
    public async Task RunAsync_SameContentNewTime_IsReusedAfterARehash()
    {
        await _harness.RunAsync(Reader, Cached, Token);
        _time.Advance(TimeSpan.FromMinutes(1));
        _stores.Write("a.txt", "alpha");

        var second = await _harness.RunAsync(Reader, Cached, Token);

        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
        Assert.Equal(2, _stores.Opened);
    }

    [Fact]
    public async Task RunAsync_FileAddedToAListedFolder_RunsAgain()
    {
        var lister = Workflow([Node("l", "test.folder-lister")]);
        await _harness.RunAsync(lister, Cached, Token);
        _stores.Write("b.txt", "bravo");

        var second = await _harness.RunAsync(lister, Cached, Token);

        var step = Assert.Single(second.OfType<WidgetSucceeded>());
        Assert.False(step.FromCache);
        Assert.Equal("a.txt,b.txt", Assert.Single(step.Outputs).Text);
        Assert.Equal(["read:Docs/"], step.Why!.Changed);
    }

    [Fact]
    public async Task RunAsync_StepThatWrites_IsNeverKept()
    {
        var writer = Workflow([Node("w", "test.file-writer")]);
        await _harness.RunAsync(writer, Cached, Token);

        var second = await _harness.RunAsync(writer, Cached, Token);

        var step = Assert.Single(second.OfType<WidgetSucceeded>());
        Assert.False(step.FromCache);
        Assert.Equal(StepWhyKind.NotCacheable, step.Why!.Kind);
    }

    [Fact]
    public async Task RunAsync_Artifact_IsMadeOnceThenReusedAndRecorded()
    {
        var drawing = Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer")], ("s.text", "d.source"));

        var first = await _harness.RunAsync(drawing, Cached, Token);
        // A second runner over the same artifacts has an empty step cache, so the step runs and asks for its artifact.
        // Reuse stays on: with it off the artifact is rebuilt on purpose (DEC-107, ArtifactTraceTests).
        var second = await new EngineHarness(services: _services, time: _time).RunAsync(drawing, Cached, Token);

        Assert.Equal("drew hi", Output(first, "d"));
        Assert.Equal("reused <svg>hi</svg>", Output(second, "d"));
        Assert.Equal($"Reports/d/drawing--preview--{Core.Artifacts.ArtifactHash.OfText("<svg>hi</svg>")[..8]}.svg", Assert.Single(_artifacts.Puts));
        Assert.Equal([ArtifactRole.Produced, ArtifactRole.Reused], _artifacts.Uses.Select(use => use.Role));
        Assert.All(_artifacts.Uses, use => Assert.Equal("d", use.StepId));
    }

    [Fact]
    public async Task RunAsync_CachedStepWithArtifacts_RecordsThemAsReused()
    {
        var drawing = Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer")], ("s.text", "d.source"));
        await _harness.RunAsync(drawing, Cached, Token);

        var second = await _harness.RunAsync(drawing, Cached, Token);

        Assert.True(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "d").FromCache);
        Assert.Equal([ArtifactRole.Produced, ArtifactRole.Reused], _artifacts.Uses.Select(use => use.Role));
    }

    [Fact]
    public async Task RunAsync_NoProject_KeepsNoArtifacts()
    {
        var drawing = Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer")], ("s.text", "d.source"));

        await _harness.RunAsync(drawing, RunOptions.Default, Token);
        var second = await _harness.RunAsync(drawing, RunOptions.Default, Token);

        Assert.Equal("drew hi", Output(second, "d"));
        Assert.Empty(_artifacts.Puts);
    }

    [Fact]
    public async Task RunAsync_OverTheRunBudget_KeepsNothingButSucceeds()
    {
        var harness = new EngineHarness(new EngineOptions { MaxArtifactBytesPerRun = 4 }, services: new ServiceCollection().AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>().AddSingleton<IArtifactWorkspace>(_artifacts).BuildServiceProvider(), time: _time);
        var drawing = Workflow([Node("s", "test.source", new JsonObject { ["value"] = "hi" }), Node("d", "test.drawer")], ("s.text", "d.source"));

        var events = await harness.RunAsync(drawing, Cached, Token);

        Assert.Equal("drew hi", Output(events, "d"));
        Assert.Empty(_artifacts.Puts);
    }

    [Fact]
    public async Task RunAsync_ReportedIssue_IsRaisedNamedAndMaskedAndCachedWithTheStep()
    {
        var reporter = Workflow([Node("x", "test.reporter")]);

        var first = await _harness.RunAsync(reporter, Cached, Token);
        var second = await _harness.RunAsync(reporter, Cached, Token);

        var raised = Assert.Single(first.OfType<IssueRaised>());
        Assert.Equal("x", raised.WidgetId);
        Assert.StartsWith("Reporter: Value 0 came back empty", raised.Issue.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-proj-abcdefghijklmnopqrstuvwxyz0123456789", raised.Issue.Message, StringComparison.Ordinal);
        Assert.Null(raised.Issue.Fix);
        Assert.NotEqual("other", raised.Issue.Target?.WidgetId);
        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
        Assert.Equal(raised.Issue, Assert.Single(second.OfType<IssueRaised>()).Issue);
    }

    [Fact]
    public async Task RunAsync_ManyReportedIssues_KeepsTheFirstTwenty()
    {
        var events = await _harness.RunAsync(Workflow([Node("x", "test.reporter", new JsonObject { ["count"] = 30 })]), Token);

        Assert.Equal(20, events.OfType<IssueRaised>().Count());
    }

    private static string? Output(List<RunEvent> events, string widgetId) =>
        Assert.Single(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == widgetId).Outputs).Text;
}
