using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Follows a run to its end across lost connections (R8.13). A run goes on on the server whatever happens to its
/// stream, so when the stream ends before <see cref="RunCompleted"/> the follower asks the run's log for the events
/// after the last one it got, a few times, and goes on from there. Positions count a run's events from 1, so the
/// position of the last event received is how many were received.
/// </summary>
public static class RunFollower
{
    /// <summary>How many times in a row a lost stream is taken up again before the follower gives up.</summary>
    public const int MaxReconnects = 3;

    /// <summary>The wait before the second try; the first is at once and each later one waits this much longer.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(1);

    /// <summary>Follows a run's events to <see cref="RunCompleted"/>, taking the stream up again where it broke.</summary>
    /// <param name="api">The editor API.</param>
    /// <param name="first">The run's stream as it was started or found.</param>
    /// <param name="runId">The run's id when it is known already; else it is read from <see cref="RunStarted"/>.</param>
    /// <param name="wait">The wait before the second try in a row; <see cref="DefaultWait"/> in the editor.</param>
    /// <param name="cancellationToken">Stops following.</param>
    /// <returns>
    /// The run's events, each once and in order. The sequence ends without <see cref="RunCompleted"/> when the run
    /// can't be followed any more: its id never arrived, the server has no such run for the caller, or every try in a
    /// row failed. An <see cref="ApiException"/> of the first stream is thrown on, as the caller's to show.
    /// </returns>
    public static async IAsyncEnumerable<RunEvent> FollowAsync(
        IEditorApi api, IAsyncEnumerable<RunEvent> first, string? runId, TimeSpan wait, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(first);
        var received = 0;
        var events = first;
        var again = false;
        for (var tries = 0; ; tries++)
        {
            var gone = false;
            var enumerator = events.GetAsyncEnumerator(cancellationToken);
            try
            {
                while (true)
                {
                    RunEvent runEvent;
                    try
                    {
                        if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                        {
                            break;
                        }

                        runEvent = enumerator.Current;
                    }
                    catch (ApiException exception) when (again && exception.Status is not (ApiException.Unauthorized or ApiException.Unreachable))
                    {
                        // The server answered and has no such run for the caller: asking again changes nothing.
                        gone = true;
                        break;
                    }
                    catch (Exception exception) when (Lost(exception, again, cancellationToken))
                    {
                        break;
                    }

                    received++;
                    tries = 0;
                    runId = runEvent is RunStarted started ? started.RunId : runId;
                    yield return runEvent;
                    if (runEvent is RunCompleted)
                    {
                        yield break;
                    }
                }
            }
            finally
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }

            if (gone || runId is null || tries >= MaxReconnects)
            {
                yield break;
            }

            if (tries > 0)
            {
                await Task.Delay(wait * tries, cancellationToken).ConfigureAwait(false);
            }

            again = true;
            events = api.FollowRunAsync(runId, received, cancellationToken);
        }
    }

    // A stream that broke, or a new try that can't reach the server: the follower tries again. What the server
    // answers to the first request (a refused run, a server that can't be reached) is the caller's to show, signed out
    // is the page's to handle, and a cancelled token is the caller stopping.
    private static bool Lost(Exception exception, bool again, CancellationToken cancellationToken) => exception switch
    {
        ApiException api => again && api.Status == ApiException.Unreachable,
        HttpRequestException or IOException => true,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        _ => false,
    };
}
