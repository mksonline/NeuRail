using NeuRail.Core.Runs;
using NeuRail.Web.Runs;

namespace NeuRail.Web.Tests.Runs;

/// <summary>A live run's events (R8.10, R8.12): any reader follows from a position, and leaving changes nothing.</summary>
public sealed class RunFeedTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Read_FromTheStart_GivesWhatWasAppendedThenWhatComesUntilTheFeedEnds()
    {
        var feed = new RunFeed();
        feed.Append(new RunStarted("run", "main"));
        var reading = ReadAllAsync(feed, 0);

        feed.Append(new WidgetStarted("hello"));
        feed.Append(new RunCompleted(RunStatus.Succeeded, [], 3));
        feed.Complete();
        var entries = await reading;

        Assert.Equal([1, 2, 3], entries.Select(entry => entry.Position));
        Assert.Equal([typeof(RunStarted), typeof(WidgetStarted), typeof(RunCompleted)], entries.Select(entry => entry.Event.GetType()));
    }

    [Fact]
    public async Task Read_FromAPosition_SkipsWhatTheReaderHas()
    {
        var feed = new RunFeed();
        feed.Append(new RunStarted("run", "main"));
        feed.Append(new WidgetStarted("hello"));
        feed.Append(new RunCompleted(RunStatus.Succeeded, [], 3));
        feed.Complete();

        var entries = await ReadAllAsync(feed, 2);
        var beyond = await ReadAllAsync(feed, 99);

        Assert.Equal(3, Assert.Single(entries).Position);
        Assert.Empty(beyond);
        Assert.Equal(3, feed.Count);
        Assert.Single(feed.Snapshot(2));
    }

    [Fact]
    public async Task Read_AReaderThatLeaves_ChangesNothingForTheRunOrOtherReaders()
    {
        var feed = new RunFeed();
        feed.Append(new RunStarted("run", "main"));
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var gone = ReadAllAsync(feed, 0, leaving.Token);
        var staying = ReadAllAsync(feed, 0);

        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        feed.Append(new RunCompleted(RunStatus.Succeeded, [], 3));
        feed.Complete();

        Assert.Equal([1, 2], (await staying).Select(entry => entry.Position));
    }

    [Fact]
    public void Append_AfterTheFeedEnded_IsIgnored()
    {
        var feed = new RunFeed();
        feed.Append(new RunStarted("run", "main"));
        feed.Complete();

        feed.Append(new WidgetStarted("late"));

        Assert.Equal(1, feed.Count);
    }

    private static async Task<List<RunLogEntry>> ReadAllAsync(RunFeed feed, int after, CancellationToken? cancellationToken = null)
    {
        var entries = new List<RunLogEntry>();
        await foreach (var entry in feed.ReadAsync(after, cancellationToken ?? Ct))
        {
            entries.Add(entry);
        }

        return entries;
    }
}
