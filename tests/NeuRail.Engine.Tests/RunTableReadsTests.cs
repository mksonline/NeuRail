using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Data is read once per run (R10.18): a read that asks to be shared reaches its source once, and only in that run.</summary>
public sealed class RunTableReadsTests
{
    private static readonly DataTableQuery People = new() { Connection = new CredentialRef("hr-db"), Table = "People", Ontology = "hr", Thing = "Person", MaxRows = 10, ShareInRun = true };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAsync_SameReadTwice_ReadsOnce()
    {
        var (reads, count) = (new RunTableReads(), 0);
        Task<Table> Read(DataTableQuery _) => Task.FromResult(Rows(++count));

        var first = await reads.GetAsync(People, Read, null, Token);
        var second = await reads.GetAsync(People with { Timeout = TimeSpan.FromSeconds(5), Report = _ => { } }, Read, null, Token);

        Assert.Same(first, second);
        Assert.Equal((1, 1), (count, reads.Count));
    }

    [Fact]
    public async Task GetAsync_AnotherRead_ReadsAgain()
    {
        var (reads, count) = (new RunTableReads(), 0);
        Task<Table> Read(DataTableQuery _) => Task.FromResult(Rows(++count));
        DataTableQuery[] others =
        [
            People with { MaxRows = 11 },
            People with { Table = "Others" },
            People with { Ontology = "other" },
            People with { Floor = Sensitivity.Confidential },
            People with { TagByHints = false },
            People with { Connection = new CredentialRef("other-db") },
            People with { Sql = "SELECT 1", Parameters = new Dictionary<string, object?> { ["a"] = 1 } },
            People with { Sql = "SELECT 1", Parameters = new Dictionary<string, object?> { ["a"] = 2 } },
            People with { Sql = "SELECT 1", Parameters = new Dictionary<string, object?> { ["a"] = "2" } },
            new() { Store = "Docs", Path = "people.csv", ShareInRun = true },
            new() { Store = "Docs", Path = "people.xlsx", Sheet = "One", ShareInRun = true },
        ];

        await reads.GetAsync(People, Read, null, Token);
        foreach (var other in others)
        {
            await reads.GetAsync(other, Read, null, Token);
        }

        Assert.Equal(others.Length + 1, count);
    }

    [Fact]
    public void KeyOf_ParametersInAnotherOrder_IsTheSame()
    {
        var one = People with { Parameters = new Dictionary<string, object?> { ["a"] = 1, ["b"] = null } };
        var other = People with { Parameters = new Dictionary<string, object?> { ["b"] = null, ["a"] = 1 } };

        Assert.Equal(RunTableReads.KeyOf(one), RunTableReads.KeyOf(other));
    }

    [Fact]
    public void KeyOf_PartsThatRunTogether_AreToldApart()
    {
        // "ab" + "c" is not "a" + "bc".
        Assert.NotEqual(
            RunTableReads.KeyOf(new DataTableQuery { Store = "ab", Path = "c" }),
            RunTableReads.KeyOf(new DataTableQuery { Store = "a", Path = "bc" }));
    }

    [Fact]
    public async Task GetAsync_ReadFails_IsNotKept()
    {
        var (reads, count) = (new RunTableReads(), 0);

        await Assert.ThrowsAsync<WidgetException>(() => reads.GetAsync(People, _ => Task.FromException<Table>(new WidgetException("down", "wait")), null, Token));
        var table = await reads.GetAsync(People, _ => Task.FromResult(Rows(++count)), null, Token);

        Assert.Equal((1, 1), (count, table.Rows.Count));
    }

    [Fact]
    public async Task GetAsync_ReadThrowsAtOnce_IsNotKeptEither()
    {
        var (reads, count) = (new RunTableReads(), 0);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reads.GetAsync(People, _ => throw new InvalidOperationException("no source"), null, Token));
        var table = await reads.GetAsync(People, _ => Task.FromResult(Rows(++count)), null, Token);

        Assert.Equal((1, 0), (table.Rows.Count, reads.Count - 1));
    }

    [Fact]
    public async Task GetAsync_RowsKeptUnderAnotherStamp_AreReadAgain()
    {
        // A file's tags label its rows: rows kept before a tag was added would be given without the label (DEC-175).
        var (reads, count) = (new RunTableReads(), 0);
        Task<Table> Read(DataTableQuery _) => Task.FromResult(Rows(++count));

        var before = await reads.GetAsync(People, Read, "tags-1", Token);
        var same = await reads.GetAsync(People, Read, "tags-1", Token);
        var after = await reads.GetAsync(People, Read, "tags-2", Token);

        Assert.Same(before, same);
        Assert.NotSame(before, after);
        Assert.Same(after, await reads.GetAsync(People, Read, "tags-2", Token));
        Assert.Equal((2, 1), (count, reads.Count));
    }

    [Fact]
    public async Task GetAsync_SecondStep_IsToldWhatTheReadLeftOut()
    {
        // The read reports once, to the step that made it; a step that gets the kept rows is told the same.
        var reads = new RunTableReads();
        var issue = new ValidationIssue("FCH6014", IssueSeverity.Warning, "3 cells have no saved value.");
        Task<Table> Read(DataTableQuery asked)
        {
            asked.Report!(issue);
            return Task.FromResult(Rows(1));
        }

        var (first, second) = (new List<ValidationIssue>(), new List<ValidationIssue>());
        await reads.GetAsync(People with { Report = first.Add }, Read, null, Token);
        await reads.GetAsync(People with { Report = second.Add }, Read, null, Token);
        await reads.GetAsync(People, Read, null, Token);

        Assert.Equal([issue], first);
        Assert.Equal([issue], second);
    }

    [Fact]
    public async Task GetAsync_WaiterCancels_TheReadGoesOnForTheOthers()
    {
        var reads = new RunTableReads();
        var gate = new TaskCompletionSource<Table>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();

        var reader = reads.GetAsync(People, _ => gate.Task, null, Token);
        var waiter = reads.GetAsync(People, _ => gate.Task, null, cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        gate.SetResult(Rows(1));

        Assert.Single((await reader).Rows);
        Assert.Equal(1, reads.Count);
    }

    [Fact]
    public async Task GetAsync_MoreReadsThanARunHolds_TheRestReachTheSourceEveryTime()
    {
        // A For Each that reads another file each time: the run keeps the first ones, and no more.
        var (reads, count) = (new RunTableReads(), 0);
        Task<Table> Read(DataTableQuery _) => Task.FromResult(Rows(++count));
        DataTableQuery File(int n) => new() { Store = "Docs", Path = $"file-{n}.csv", ShareInRun = true };

        for (var n = 0; n < RunTableReads.MaxReads + 5; n++)
        {
            await reads.GetAsync(File(n), Read, null, Token);
        }

        await reads.GetAsync(File(RunTableReads.MaxReads + 1), Read, null, Token);
        await reads.GetAsync(File(0), Read, null, Token);

        Assert.Equal(RunTableReads.MaxReads, reads.Count);
        Assert.Equal(RunTableReads.MaxReads + 6, count);
    }

    [Fact]
    public async Task GetAsync_MoreCellsThanARunHolds_KeepsNoMore()
    {
        var reads = new RunTableReads();
        var wide = new Table("Wide", [.. Enumerable.Range(0, 100).Select(n => new TableColumn($"c{n}", ColumnType.Number))], [.. Enumerable.Range(0, 10_000).Select(_ => (IReadOnlyList<object?>)new object?[100])]);
        DataTableQuery File(int n) => new() { Store = "Docs", Path = $"wide-{n}.csv", ShareInRun = true };

        for (var n = 0; n < 8; n++)
        {
            await reads.GetAsync(File(n), _ => Task.FromResult(wide), null, Token);
        }

        // Five reads of a million cells fill it; a forgotten one makes room again.
        Assert.Equal((5, RunTableReads.MaxCells), (reads.Count, reads.Cells));
        reads.Forget(File(0));
        Assert.Equal((4, RunTableReads.MaxCells - 1_000_000), (reads.Count, reads.Cells));
    }

    [Fact]
    public async Task GetAsync_TheReadingStepStops_AWaiterReadsForItself()
    {
        // The first step's time runs out while it reads: its read is cancelled, and that is not the second step's stop.
        var reads = new RunTableReads();
        using var first = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Table> Slow(DataTableQuery _)
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, first.Token);
            return Rows(1);
        }

        var reader = reads.GetAsync(People, Slow, null, first.Token);
        await started.Task;
        var waiter = reads.GetAsync(People, _ => Task.FromResult(Rows(2)), null, Token);
        await first.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader);
        Assert.Equal(2, (await waiter).Rows.Count);
        Assert.Equal(1, reads.Count);
    }

    [Fact]
    public async Task GetAsync_AReadFailsWithNobodyWaiting_IsTakenOut()
    {
        var reads = new RunTableReads();
        using var first = new CancellationTokenSource();

        // Continuations run inside SetException, so the read has taken itself out when it returns.
        var gate = new TaskCompletionSource<Table>();

        var reader = reads.GetAsync(People, _ => gate.Task, null, first.Token);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader);
        Assert.Equal(1, reads.Count);
        gate.SetException(new WidgetException("down", "wait"));

        Assert.Equal(0, reads.Count);
    }

    [Fact]
    public async Task Forget_ThenTheSameRead_ReadsAgain()
    {
        var (reads, count) = (new RunTableReads(), 0);
        Task<Table> Read(DataTableQuery _) => Task.FromResult(Rows(++count));

        await reads.GetAsync(People, Read, null, Token);
        reads.Forget(People);
        var again = await reads.GetAsync(People, Read, null, Token);

        Assert.Equal((2, 2), (count, again.Rows.Count));
    }

    [Fact]
    public async Task ReadAsync_NotShared_ReachesTheSourceEveryTime()
    {
        var source = new Counting();
        var shared = new SharedDataTableSource(source, new RunTableReads());

        await shared.ReadAsync(People with { ShareInRun = false }, Token);
        await shared.ReadAsync(People with { ShareInRun = false }, Token);
        await shared.ReadAsync(People, Token);
        await shared.ReadAsync(People, Token);
        var refreshed = await shared.RefreshAsync(People, null, Token);

        Assert.Equal(4, source.Reads);
        Assert.Same(refreshed, await shared.ReadAsync(People, Token));
    }

    [Fact]
    public async Task RunAsync_TwoStepsShareARead_TheSourceIsReadOncePerRun()
    {
        var source = new Counting();
        var services = new ServiceCollection().AddSingleton<IDataTableSource>(source).AddWidgetService<IDataTableSource>().BuildServiceProvider();
        var harness = new EngineHarness(catalog: new WidgetCatalog([typeof(SharedReadWidget)]), services: services);
        var workflow = Workflow([Node("a", "test.shared-read"), Node("b", "test.shared-read"), Node("c", "test.shared-read", new() { ["shared"] = false })]);

        var first = await harness.RunAsync(workflow, Token);
        var second = await harness.RunAsync(workflow, Token);

        // a and b see the same rows; c asks for its own read; the next run reads afresh.
        var (one, two) = (Said(first), Said(second));
        Assert.Equal(one[0], one[1]);
        Assert.NotEqual(one[0], one[2]);
        Assert.Equal(two[0], two[1]);
        Assert.NotEqual(one[0], two[0]);
        Assert.Equal(4, source.Reads);
    }

    private static List<string?> Said(List<RunEvent> events) =>
        [.. events.OfType<WidgetSucceeded>().OrderBy(step => step.WidgetId, StringComparer.Ordinal).Select(step => step.Outputs.Single().Text)];

    private static Table Rows(int count) => new("People", [new("n", ColumnType.Number)], [.. Enumerable.Range(0, count).Select(IReadOnlyList<object?> (n) => [(decimal)n])]);

    private sealed class Counting : IDataTableSource
    {
        private readonly Lock _gate = new();

        public int Reads { get; private set; }

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(Rows(++Reads));
            }
        }
    }

    /// <summary>Reads a table, shared in the run or not, and says which read of the source it got.</summary>
    [Widget("test.shared-read", "Shared read", "Testing")]
    public sealed class SharedReadWidget : WidgetBase
    {
        [Property("Shared")]
        public bool Shared { get; set; } = true;

        [Output("Text")]
        public Output<string> Text { get; } = new();

        protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
        {
            var table = await context.Services.GetRequiredService<IDataTableSource>().ReadAsync(People with { ShareInRun = Shared }, cancellationToken);
            context.Set(Text, $"read {table.Rows.Count}");
        }
    }
}
