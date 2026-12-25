using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Engine.Tests;

/// <summary>A <see cref="WorkflowRunner"/> with a fake clock and a captured log, and helpers to read its events.</summary>
internal sealed class EngineHarness
{
    public const string WorkspaceId = "workspace-1";

    public EngineHarness(EngineOptions? options = null, IWidgetCatalog? catalog = null, IServiceProvider? services = null, FakeTimeProvider? time = null)
    {
        Time = time ?? new FakeTimeProvider();
        options ??= new EngineOptions();
        Cache = new StepCache(Time, options);
        Runner = new WorkflowRunner(
            catalog ?? Workflows.Catalog,
            services ?? new ServiceCollection().AddSingleton<TimeProvider>(Time).AddWidgetService<TimeProvider>().BuildServiceProvider(),
            options,
            Time,
            new TestLoggerFactory(Logger),
            Cache);
    }

    public FakeTimeProvider Time { get; }

    public TestLogger Logger { get; } = new();

    public WorkflowRunner Runner { get; }

    /// <summary>Gets the step cache the runner uses.</summary>
    public StepCache Cache { get; }

    public Task<List<RunEvent>> RunAsync(WorkflowDocument workflow, CancellationToken cancellationToken) =>
        RunAsync(workflow, RunOptions.Default, cancellationToken);

    /// <summary>Runs <paramref name="workflow"/> with <paramref name="options"/> and collects its events.</summary>
    public async Task<List<RunEvent>> RunAsync(WorkflowDocument workflow, RunOptions options, CancellationToken cancellationToken, string workspaceId = WorkspaceId)
    {
        var events = new List<RunEvent>();
        await foreach (var runEvent in Runner.RunAsync(workflow, workspaceId, options, cancellationToken))
        {
            events.Add(runEvent);
        }

        return events;
    }

    /// <summary>Describes events in a line each, so a test can compare a whole run at once.</summary>
    public static string Describe(RunEvent runEvent) => runEvent switch
    {
        RunStarted started => $"run of {started.WorkflowId} started",
        WidgetStarted started => $"{started.WidgetId} started",
        WidgetSucceeded { Outputs.Count: 0 } succeeded => $"{succeeded.WidgetId} succeeded{(succeeded.FromCache ? " from cache" : string.Empty)}",
        WidgetSucceeded succeeded => $"{succeeded.WidgetId} succeeded{(succeeded.FromCache ? " from cache" : string.Empty)}: {string.Join(", ", succeeded.Outputs.Select(output => $"{output.PortId}={output.Text}"))}",
        WidgetFailed failed => $"{failed.WidgetId} failed: {failed.Message}",
        WidgetSkipped { Kind: SkipKind.NotTaken } skipped => $"{skipped.WidgetId} not taken",
        WidgetSkipped skipped => $"{skipped.WidgetId} skipped: {skipped.Reason}",
        IterationStarted started => $"{started.FrameId} item {started.Index} started",
        IterationCompleted completed => $"{completed.FrameId} item {completed.Index} {completed.Status}",
        IssueRaised raised => $"{raised.WidgetId} {raised.Issue.Code}",
        ResultPublished published => $"{published.WidgetId} published {published.DataType} \"{published.Title}\": {published.Value}",
        TraceRaised trace => $"{trace.WidgetId} trace {trace.Entry.Kind}: {trace.Entry.Message}",
        RunPaused { Item: { } item } paused => $"paused at {paused.WidgetId} {paused.Breakpoint} item {item}",
        RunPaused paused => $"paused at {paused.WidgetId} {paused.Breakpoint}",
        RunResumed resumed => $"{resumed.WidgetId} resumed: {resumed.How}",
        ApprovalRequested asked => $"{asked.WidgetId} asks for {asked.Name}: {string.Join(", ", asked.Inputs.Select(input => $"{input.Key}={input.Value}"))}",
        ApprovalAnswered answered => $"{answered.WidgetId} answered: {answered.Answer}",
        ToolCallReported reported => $"{reported.WidgetId} call {reported.Call.Tool} {reported.Call.State}: {reported.Call.Result}",
        RunCompleted completed => $"run {completed.Status}",
        _ => throw new ArgumentOutOfRangeException(nameof(runEvent)),
    };
}
