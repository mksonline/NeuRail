using System.Globalization;
using System.Text;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// The one rule for applying corrections (spec §7, DEC-093), shared by widgets and the browser: a correction applies to
/// the inference with its subject and kind while the inference's anchor is the one it was made against; otherwise it is
/// stale and never applied silently.
/// </summary>
public static class Overrides
{
    /// <summary>Applies the corrections that match an inference.</summary>
    /// <param name="inference">The inference as the rule or model made it.</param>
    /// <param name="corrections">The widget's corrections.</param>
    /// <returns>The inference with its status and correction, and the correction that applied, if any.</returns>
    public static InferenceResolution Resolve(Inference inference, IReadOnlyList<Override>? corrections)
    {
        ArgumentNullException.ThrowIfNull(inference);
        var match = Find(corrections, inference.Subject, inference.Kind);
        if (match is null)
        {
            return new InferenceResolution(inference, null, Stale: false);
        }

        if (!string.Equals(match.BasedOn, inference.Anchor, StringComparison.Ordinal))
        {
            return new InferenceResolution(inference with { Status = InferenceStatus.Stale, Correction = match.Value }, null, Stale: true) { Unapplied = match };
        }

        var resolved = match.Action switch
        {
            OverrideAction.Confirm => inference with { Status = InferenceStatus.Confirmed },
            OverrideAction.Choose or OverrideAction.Edit => inference with { Status = InferenceStatus.Overridden, Correction = match.Value },
            OverrideAction.Reject => inference with { Status = InferenceStatus.Rejected },
            _ => inference,
        };
        return new InferenceResolution(resolved, match, Stale: false);
    }

    /// <summary>The correction for a subject and kind: the last one when several were written by hand.</summary>
    /// <param name="corrections">The corrections.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>The correction, or <see langword="null"/>.</returns>
    public static Override? Find(IReadOnlyList<Override>? corrections, string subject, string kind) =>
        corrections?.LastOrDefault(correction => correction.Subject == subject && correction.Kind == kind);

    /// <summary>The corrections with one added, replacing any for the same subject and kind.</summary>
    /// <param name="corrections">The corrections.</param>
    /// <param name="correction">The new one.</param>
    /// <returns>The new list.</returns>
    public static IReadOnlyList<Override> With(IReadOnlyList<Override>? corrections, Override correction)
    {
        ArgumentNullException.ThrowIfNull(correction);
        return [.. Without(corrections, correction.Subject, correction.Kind), correction];
    }

    /// <summary>The corrections without the one for a subject and kind.</summary>
    /// <param name="corrections">The corrections.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>The new list.</returns>
    public static IReadOnlyList<Override> Without(IReadOnlyList<Override>? corrections, string subject, string kind) =>
        [.. (corrections ?? []).Where(correction => correction.Subject != subject || correction.Kind != kind)];

    /// <summary>The corrections whose question is gone (no inference has their subject and kind): stale too.</summary>
    /// <param name="corrections">The corrections.</param>
    /// <param name="inferences">The run's inferences.</param>
    /// <returns>The corrections that matched nothing.</returns>
    public static IReadOnlyList<Override> Unmatched(IReadOnlyList<Override>? corrections, IEnumerable<Inference> inferences)
    {
        var asked = inferences.Select(inference => (inference.Subject, inference.Kind)).ToHashSet();
        return [.. (corrections ?? []).Where(correction => !asked.Contains((correction.Subject, correction.Kind)))];
    }

    /// <summary>
    /// The trace entry that tells the Live Terminal which corrections applied (<see cref="ArtifactTrace.Override"/>), or
    /// <see langword="null"/> when none did.
    /// </summary>
    /// <param name="applied">The resolutions of the step.</param>
    /// <returns>The entry, or <see langword="null"/>.</returns>
    public static TraceEntry? Trace(IEnumerable<InferenceResolution> applied)
    {
        var lines = new StringBuilder();
        var count = 0;
        foreach (var resolution in applied.Where(resolution => resolution.Applied is not null))
        {
            var correction = resolution.Applied!;
            if (count < ArtifactTrace.MaxIdsPerRole)
            {
                lines.Append(CultureInfo.InvariantCulture, $"{correction.Kind}/{correction.Subject} → {Describe(correction)}\n");
            }

            count++;
        }

        return count == 0
            ? null
            : TraceEntry.Create(
                TraceKind.Decision,
                count == 1 ? "1 correction of yours applied" : $"{count} corrections of yours applied",
                new Dictionary<string, string> { [ArtifactTrace.Override] = lines.ToString().TrimEnd('\n') });
    }

    private static string Describe(Override correction) => correction.Action switch
    {
        OverrideAction.Confirm => "confirmed",
        OverrideAction.Regenerate => correction.Hint is { Length: > 0 } hint ? $"asked again: \"{Cut(hint)}\"" : "asked again",
        OverrideAction.Reject => "rejected",
        _ => $"\"{Cut(correction.Value ?? string.Empty)}\"",
    };

    private static string Cut(string text) => text.Length <= 80 ? text : text[..79] + "…";
}

/// <summary>An inference after the corrections that match it.</summary>
/// <param name="Inference">The inference, with its status and correction.</param>
/// <param name="Applied">The correction that applied, or <see langword="null"/>.</param>
/// <param name="Stale">Whether a correction matched but was made against another input, so it didn't apply.</param>
public sealed record InferenceResolution(Inference Inference, Override? Applied, bool Stale)
{
    /// <summary>The stale correction that didn't apply, when <see cref="Stale"/>.</summary>
    public Override? Unapplied { get; init; }

    /// <summary>The answer to use: the corrected value for Choose and Edit, else the inferred one.</summary>
    public string? Answer => Applied is { ReplacesValue: true } correction ? correction.Value : Inference.Answer;
}
