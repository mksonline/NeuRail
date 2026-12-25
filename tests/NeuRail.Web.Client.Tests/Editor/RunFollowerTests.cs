using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Following a run across lost connections (R8.13): each event once, from where the stream broke.</summary>
public sealed class RunFollowerTests
{
    private static readonly RunEvent[] Run =
    [
        new RunStarted("run-1", "main"),
        new WidgetStarted("a"),
        new WidgetSucceeded("a", [], 1),
        new RunCompleted(RunStatus.Succeeded, [], 2),
    ];

    private readonly FakeNeuRailApi _api = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Follow_AWholeStream_GivesItAndAsksNothing()
    {
        var events = await ReadAsync(Stream(Run));

        Assert.Equal(Run, events);
        Assert.Empty(_api.Followed);
    }

    [Fact]
    public async Task Follow_StreamEndsBeforeTheRunDoes_GoesOnAfterTheLastEventItGot()
    {
        _api.RunLogs["run-1"] = [.. Run];

        var events = await ReadAsync(Stream(Run.Take(2)));

        Assert.Equal(Run, events);
        Assert.Equal([("run-1", 2)], _api.Followed);
    }

    [Fact]
    public async Task Follow_StreamThrowsAsALostConnectionDoes_GoesOnAfterTheLastEventItGot()
    {
        _api.RunLogs["run-1"] = [.. Run];

        var events = await ReadAsync(Stream(Run.Take(3), new HttpRequestException("The connection was reset.")));

        Assert.Equal(Run, events);
        Assert.Equal([("run-1", 3)], _api.Followed);
    }

    [Fact]
    public async Task Follow_ARunFoundAfterAReload_NeedsNoRunStartedToKnowItsId()
    {
        _api.RunLogs["run-1"] = [.. Run];

        var events = await ReadAsync(Stream([]), runId: "run-1");

        Assert.Equal(Run, events);
        Assert.Equal([("run-1", 0)], _api.Followed);
    }

    [Fact]
    public async Task Follow_TheServerHasNoSuchRun_EndsWithoutAskingAgain()
    {
        // 404: the run isn't the caller's or isn't known. Asking again changes nothing.
        var events = await ReadAsync(Stream(Run.Take(2)));

        Assert.Equal(Run.Take(2), events);
        Assert.Single(_api.Followed);
    }

    [Fact]
    public async Task Follow_TheServerCanNotBeReached_TriesAFewTimesThenEnds()
    {
        _api.FailWith(nameof(IEditorApi.FollowRunAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));

        var events = await ReadAsync(Stream(Run.Take(2)));

        Assert.Equal(Run.Take(2), events);
        Assert.Equal(RunFollower.MaxReconnects, _api.Calls.Count(call => call.StartsWith("FollowRun", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Follow_TheFirstRequestIsRefused_IsTheCallersToShow()
    {
        // A run the server refuses (400), or a server that can't be reached for the first request, isn't a lost stream.
        var refused = new ApiException("Send the workflow.", 400);

        var thrown = await Assert.ThrowsAsync<ApiException>(() => ReadAsync(Stream([], refused), runId: "run-1"));

        Assert.Same(refused, thrown);
        Assert.Empty(_api.Followed);
    }

    [Fact]
    public async Task Follow_NoRunIdEverArrived_EndsWithoutAsking()
    {
        var events = await ReadAsync(Stream([]));

        Assert.Empty(events);
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task Follow_SignedOut_IsThePagesToHandle()
    {
        var signedOut = new ApiException("You were signed out.", ApiException.Unauthorized);

        var thrown = await Assert.ThrowsAsync<ApiException>(() => ReadAsync(Stream(Run.Take(1), signedOut)));

        Assert.Same(signedOut, thrown);
    }

    [Fact]
    public async Task Follow_Cancelled_StopsFollowing()
    {
        using var stop = new CancellationTokenSource();
        var events = new List<RunEvent>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var runEvent in RunFollower.FollowAsync(_api, Held(Run.Take(2), stop), null, TimeSpan.Zero, stop.Token))
            {
                events.Add(runEvent);
            }
        });

        Assert.Equal(Run.Take(2), events);
        Assert.Empty(_api.Followed);
    }

    private async Task<List<RunEvent>> ReadAsync(IAsyncEnumerable<RunEvent> first, string? runId = null)
    {
        var events = new List<RunEvent>();
        await foreach (var runEvent in RunFollower.FollowAsync(_api, first, runId, TimeSpan.Zero, Ct))
        {
            events.Add(runEvent);
        }

        return events;
    }

    private static async IAsyncEnumerable<RunEvent> Stream(IEnumerable<RunEvent> events, Exception? then = null)
    {
        foreach (var runEvent in events)
        {
            yield return runEvent;
        }

        await Task.CompletedTask;
        if (then is not null)
        {
            throw then;
        }
    }

    // Gives its events, then the caller stops following while the stream waits for more.
    private static async IAsyncEnumerable<RunEvent> Held(IEnumerable<RunEvent> events, CancellationTokenSource stop)
    {
        foreach (var runEvent in events)
        {
            yield return runEvent;
        }

        await stop.CancelAsync();
        stop.Token.ThrowIfCancellationRequested();
    }
}
