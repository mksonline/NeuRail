using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Artifacts;

namespace NeuRail.Web.Artifacts;

/// <summary>
/// Runs the artifact clean-up after runs (spec §8, DEC-092): once a run's events have all gone out, at most once every
/// <see cref="Interval"/> per workspace, and never twice at the same time for one workspace. A failure is logged by
/// <see cref="ArtifactMaintenance.TrySweepAsync"/> and never reaches the run.
/// </summary>
/// <param name="maintenance">The clean-up.</param>
/// <param name="time">The clock.</param>
internal sealed class ArtifactSweeper(ArtifactMaintenance maintenance, TimeProvider time)
{
    /// <summary>The least time between two clean-ups of one workspace.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _last = new();

    /// <summary>Passes a run's events on, then cleans up the workspace's artifacts if it is due.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="events">The run's events.</param>
    /// <param name="cancellationToken">Cancels the enumeration.</param>
    /// <returns>The same events.</returns>
    public async IAsyncEnumerable<RunEvent> AfterRunAsync(Guid workspaceId, IAsyncEnumerable<RunEvent> events, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in events.WithCancellation(cancellationToken))
        {
            yield return item;
        }

        await SweepIfDueAsync(workspaceId, cancellationToken);
    }

    /// <summary>Cleans up a workspace if its last clean-up was at least <see cref="Interval"/> ago.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the clean-up.</param>
    /// <returns>Whether a clean-up ran.</returns>
    public async Task<bool> SweepIfDueAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var last = _last.GetOrAdd(workspaceId, DateTimeOffset.MinValue);
        if (now - last < Interval || !_last.TryUpdate(workspaceId, now, last))
        {
            return false;
        }

        await maintenance.TrySweepAsync(workspaceId, cancellationToken);
        return true;
    }
}
