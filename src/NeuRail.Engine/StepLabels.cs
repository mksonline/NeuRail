using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Engine;

/// <summary>
/// The sensitivity labels of a run's steps (DEC-099): what a step inherits from the steps linked into it, what a
/// cached step's label is now, and where a finished step's label is kept for the steps after it.
/// </summary>
internal static class StepLabels
{
    /// <summary>
    /// The highest label of the steps linked into a widget (DEC-099): labels never fall along a link. A widget inside a
    /// frame can read the item without a link (<c>{{item}}</c>), so the frame's owner counts as linked (DEC-144).
    /// </summary>
    /// <param name="widget">The widget.</param>
    /// <param name="state">The run.</param>
    /// <returns>The label, or <see langword="null"/> when no step before it has one.</returns>
    public static Sensitivity? Upstream(AnalyzedWidget widget, RunState state) => widget.Incoming
        .Select(link => link.From.Id)
        .Concat(widget.Frame is { } frame ? [frame.Owner.Id] : [])
        .Select(id => state.Labels.TryGetValue(id, out var label) ? label : (Sensitivity?)null)
        .Aggregate((Sensitivity?)null, Labels.Max);

    /// <summary>Records a step's label for the steps after it; no label leaves what was recorded.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="state">The run.</param>
    /// <param name="label">The label, or <see langword="null"/>.</param>
    public static void Set(AnalyzedWidget widget, RunState state, Sensitivity? label)
    {
        if (label is { } known)
        {
            state.Labels[widget.Id] = known;
        }
    }

    /// <summary>
    /// A cached step's label from its recorded reads, asked of the stores again: a store may have been relabelled since.
    /// </summary>
    /// <param name="widget">The widget.</param>
    /// <param name="state">The run.</param>
    /// <param name="reads">What the cached step read.</param>
    /// <param name="cancellationToken">Cancels the lookups.</param>
    /// <returns>The label now.</returns>
    public static async Task<Sensitivity?> CachedAsync(AnalyzedWidget widget, RunState state, IReadOnlyList<SourceRead> reads, CancellationToken cancellationToken)
    {
        var label = Upstream(widget, state);
        if (reads.Count > 0 && state.Services.Host(typeof(IDocumentStores)) is IDocumentStores stores)
        {
            foreach (var store in reads.Select(read => read.Store).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                label = Labels.Max(label, await stores.SensitivityAsync(store, cancellationToken).ConfigureAwait(false));
            }
        }

        return label;
    }
}
