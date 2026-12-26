using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.Widgets.Flow;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// Store labels reach widgets (DEC-099, M13.4b): a step's label is the highest of the stores it read and the steps linked
/// into it, never falls along a link, labels what the step keeps, and a store relabelled since a cached step runs it again.
/// </summary>
public sealed class LabelFlowTests
{
    private static readonly RunOptions Cached = new() { UseCache = true, Project = new RunProject("p1", "Reports", "main") };

    private readonly FakeTags _tags = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryStores _stores;
    private readonly MemoryArtifacts _artifacts = new();
    private readonly EngineHarness _harness;
    private readonly EngineHarness _frames;

    public LabelFlowTests()
    {
        _stores = new MemoryStores(_time);
        _stores.Write("a.txt", "alpha");
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
            .AddSingleton<IDocumentStores>(_stores).AddWidgetService<IDocumentStores>()
            .AddSingleton<IDataTableSource>(new OneRow()).AddWidgetService<IDataTableSource>()
            .AddSingleton<IArtifactWorkspace>(_artifacts)
            .AddSingleton<ISourceFingerprints>(_artifacts)
            .AddSingleton<ISourceTags>(_tags)
            .BuildServiceProvider();
        _harness = new EngineHarness(services: services, time: _time);
        _frames = new EngineHarness(
            catalog: new WidgetCatalog([typeof(FileReaderWidget), typeof(LabelKeeperWidget), typeof(SourceWidget), typeof(ForEachWidget), typeof(RepeatUntilWidget)]),
            services: services,
            time: _time);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDocument ReadThenKeep(JsonObject? keeper = null) =>
        Workflow([Node("r", "test.file-reader"), Node("k", "test.label-keeper", keeper)], ("r.text", "k.text"));

    [Fact]
    public async Task RunAsync_StoreLabelled_ReachesTheNextStepAndLabelsItsFile()
    {
        _stores.Label = Sensitivity.Confidential;

        var events = await _harness.RunAsync(ReadThenKeep(), Cached, Token);

        Assert.Equal("Confidential", Output(events, "k", "label"));
        Assert.Equal(Sensitivity.Confidential, Assert.Single(_artifacts.Kept).Sensitivity);
    }

    [Fact]
    public async Task RunAsync_ATableReadFromAStore_TakesItsLabelAndIsReused()
    {
        _stores.Label = Sensitivity.Confidential;
        var workflow = Workflow([Node("r", "test.file-table"), Node("k", "test.label-keeper")], ("r.text", "k.text"));
        await _harness.RunAsync(workflow, Cached, Token);

        var second = await _harness.RunAsync(workflow, Cached, Token);

        Assert.Equal("Confidential", Output(second, "k", "label"));
        Assert.Equal(Sensitivity.Confidential, Assert.Single(_artifacts.Kept).Sensitivity);
        Assert.All(second.OfType<WidgetSucceeded>(), step => Assert.True(step.FromCache));
    }

    [Fact]
    public async Task Folder_NewFile_StepRunsAgain()
    {
        _stores.Write("photos/101.jpg", "one");
        var workflow = Workflow([Node("r", "test.file-table", new JsonObject { ["path"] = "photos/" })]);
        await _harness.RunAsync(workflow, Cached, Token);
        var kept = Assert.Single((await _harness.RunAsync(workflow, Cached, Token)).OfType<WidgetSucceeded>());
        _stores.Write("photos/102.jpg", "two");

        var after = Assert.Single((await _harness.RunAsync(workflow, Cached, Token)).OfType<WidgetSucceeded>());

        Assert.True(kept.FromCache);
        Assert.False(after.FromCache);
        Assert.Equal(0, _stores.Opened);
    }

    [Fact]
    public async Task RunAsync_ATagOfTheFileWasAdded_ReadsItAgain()
    {
        var workflow = Workflow([Node("r", "test.file-table")]);
        await _harness.RunAsync(workflow, Cached, Token);
        _tags.Stamp = "contact";

        var after = Assert.Single((await _harness.RunAsync(workflow, Cached, Token)).OfType<WidgetSucceeded>());
        var again = Assert.Single((await _harness.RunAsync(workflow, Cached, Token)).OfType<WidgetSucceeded>());

        Assert.False(after.FromCache);
        Assert.Equal(["source-tags"], after.Why!.Changed);
        Assert.True(again.FromCache);
    }

    [Fact]
    public async Task RunAsync_TheReadFoundATagItself_IsReusedTheNextTime()
    {
        var workflow = Workflow([Node("r", "test.file-table")]);
        _tags.AfterFirst = "contact";
        await _harness.RunAsync(workflow, Cached, Token);

        Assert.True(Assert.Single((await _harness.RunAsync(workflow, Cached, Token)).OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_NoLabels_StaysUnknown()
    {
        var events = await _harness.RunAsync(ReadThenKeep(), Cached, Token);

        Assert.Equal("unknown", Output(events, "k", "label"));
        Assert.Null(Assert.Single(_artifacts.Kept).Sensitivity);
    }

    [Fact]
    public async Task RunAsync_WidgetsOwnLabelHigher_IsNeverLowered()
    {
        _stores.Label = Sensitivity.Internal;

        await _harness.RunAsync(ReadThenKeep(new JsonObject { ["ownLabel"] = "confidential" }), Cached, Token);

        Assert.Equal(Sensitivity.Confidential, Assert.Single(_artifacts.Kept).Sensitivity);
    }

    [Fact]
    public async Task RunAsync_StoreAskedOncePerStep()
    {
        _stores.Label = Sensitivity.Internal;
        var twice = Workflow([Node("r", "test.file-reader"), Node("r2", "test.file-reader")]);

        await _harness.RunAsync(twice, new RunOptions(), Token);

        Assert.Equal(2, _stores.LabelAsked);
    }

    [Fact]
    public async Task RunAsync_CardsCollapsedSinceTheCachedRun_ReusesEveryStep()
    {
        // R9.16: a collapsed card is view, so it reruns nothing.
        var workflow = ReadThenKeep();
        await _harness.RunAsync(workflow, Cached, Token);

        var second = await _harness.RunAsync(workflow with { Widgets = [.. workflow.Widgets.Select(widget => widget with { Collapsed = true })] }, Cached, Token);

        Assert.All(second.OfType<WidgetSucceeded>(), step => Assert.True(step.FromCache));
    }

    [Fact]
    public async Task RunAsync_CachedReader_KeepsItsLabelForTheNextStep()
    {
        _stores.Label = Sensitivity.Internal;
        await _harness.RunAsync(ReadThenKeep(), Cached, Token);

        var second = await _harness.RunAsync(ReadThenKeep(), Cached, Token);

        Assert.All(second.OfType<WidgetSucceeded>(), step => Assert.True(step.FromCache));
        Assert.Equal("Internal", Output(second, "k", "label"));
    }

    [Fact]
    public async Task RunAsync_StoreRelabelledSinceCached_RunsAgainAndRaisesTheLabel()
    {
        _stores.Label = Sensitivity.Internal;
        await _harness.RunAsync(ReadThenKeep(), Cached, Token);
        _stores.Label = Sensitivity.Confidential;

        var second = await _harness.RunAsync(ReadThenKeep(), Cached, Token);

        var reader = second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "r");
        Assert.False(reader.FromCache);
        Assert.Equal(["store-label"], reader.Why!.Changed);
        Assert.False(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "k").FromCache);
        Assert.Equal("Confidential", Output(second, "k", "label"));
        Assert.Equal(Sensitivity.Confidential, _artifacts.Kept[^1].Sensitivity);
    }

    [Fact]
    public async Task RunAsync_WidgetsOwnLabelLower_IsRaisedToTheStores()
    {
        _stores.Label = Sensitivity.Confidential;

        await _harness.RunAsync(ReadThenKeep(new JsonObject { ["ownLabel"] = "internal" }), Cached, Token);

        Assert.Equal(Sensitivity.Confidential, Assert.Single(_artifacts.Kept).Sensitivity);
    }

    [Fact]
    public async Task RunAsync_LabelPassesThroughEveryLinkedStep()
    {
        _stores.Label = Sensitivity.Internal;
        var chain = Workflow(
            [Node("r", "test.file-reader"), Node("k", "test.label-keeper"), Node("k2", "test.label-keeper")],
            ("r.text", "k.text"), ("k.label", "k2.text"));

        var events = await _harness.RunAsync(chain, Cached, Token);

        Assert.Equal("Internal", Output(events, "k2", "label"));
    }

    // r → each; inside the frame k is linked to the item, and k2 reads it as {{item}} through a text of its own.
    [Fact]
    public async Task ForEach_ConfidentialList_LabelsTheStepsInside()
    {
        _stores.Label = Sensitivity.Confidential;
        var workflow = Workflow(
            [
                Node("r", "test.file-reader"), Node("each", ForEachWidget.TypeId), Node("k", "test.label-keeper"),
                Node("m", "test.source", new JsonObject { ["value"] = "{{item}}" }), Node("k2", "test.label-keeper"),
            ],
            ("r.text", "each.list"), ("each.item", "k.text"), ("m.text", "k2.text"), ("k.label", "each.result"))
            with
        { Frames = [Frame("each", "k", "m", "k2")] };

        var events = await _frames.RunAsync(workflow, Cached, Token);

        Assert.Equal(["Confidential", "Confidential"], new[] { "k", "k2" }.Select(id => Output(events, id, "label")));
        Assert.All(_artifacts.Kept, kept => Assert.Equal(Sensitivity.Confidential, kept.Sensitivity));
    }

    // The first round reads nothing Confidential before k; its result does, and it is the second round's item.
    [Fact]
    public async Task Repeat_RoundReadsAConfidentialStore_LabelsTheNextRound()
    {
        _stores.Label = Sensitivity.Confidential;
        var workflow = Workflow(
            [Node("rep", RepeatUntilWidget.TypeId, new JsonObject { ["condition"] = "round >= 2" }), Node("k", "test.label-keeper"), Node("r", "test.file-reader")],
            ("rep.item", "k.text"), ("r.text", "rep.result"))
            with
        { Frames = [Frame("rep", "k", "r")] };

        var events = await _frames.RunAsync(workflow, Cached, Token);

        Assert.Equal(["unknown", "Confidential"], events.OfType<WidgetSucceeded>().Where(step => step.WidgetId == "k").Select(step => step.Outputs.Single(output => output.PortId == "label").Text));
    }

    private static Frame Frame(string owner, params string[] members) =>
        new() { Id = "frame-1", Owner = owner, Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = members };

    private static string Output(IReadOnlyList<RunEvent> events, string widgetId, string portId) =>
        events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == widgetId).Outputs.Single(output => output.PortId == portId).Text;

    private sealed class FakeTags : ISourceTags
    {
        public string Stamp { get; set; } = string.Empty;

        // What the stamp becomes once it was asked for: the read that follows found something.
        public string? AfterFirst { get; set; }

        public Task<string> StampAsync(string workspaceId, string store, string path, CancellationToken cancellationToken)
        {
            var stamp = Stamp;
            Stamp = AfterFirst ?? Stamp;
            return Task.FromResult(stamp);
        }
    }

    private sealed class OneRow : IDataTableSource
    {
        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new Table("a", [new("line", ColumnType.Text)], [["alpha"]]));
    }
}
