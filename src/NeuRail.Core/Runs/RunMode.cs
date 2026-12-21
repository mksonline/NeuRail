using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>
/// How much a run renders (DEC-089): a draft checks, a final delivers. A draft changes how things are rendered, never
/// what is said or shown, so approving a draft means approving the final. <see cref="Final"/> is the zero value: a run
/// that doesn't say is final.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunMode>))]
public enum RunMode
{
    /// <summary>The quality set on each widget and the whole content: scheduled, triggered, API and template runs are always final.</summary>
    [JsonStringEnumMemberName("final")]
    Final,

    /// <summary>A quick, cheap check from the editor: widgets with a draft profile render less (one round, Markdown only, a sample).</summary>
    [JsonStringEnumMemberName("draft")]
    Draft,

    /// <summary>The plan stage only: what would be made, without rendering or saving it; widgets without a plan stage run as in a draft.</summary>
    [JsonStringEnumMemberName("planPreview")]
    PlanPreview,
}

/// <summary>Which parts of a sampled draft are rendered (DEC-089, spec §3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SampleStrategy>))]
public enum SampleStrategy
{
    /// <summary>The first part, one of each kind, flagged parts and changed parts, up to the share.</summary>
    [JsonStringEnumMemberName("smart")]
    Smart,

    /// <summary>The first parts, up to the share.</summary>
    [JsonStringEnumMemberName("start")]
    Start,

    /// <summary>Every k-th part, spread over the whole.</summary>
    [JsonStringEnumMemberName("spread")]
    Spread,

    /// <summary>Only the parts the user picked (<see cref="SampleOptions.Selection"/>).</summary>
    [JsonStringEnumMemberName("selected")]
    Selected,

    /// <summary>Only the parts whose inputs changed since the last draft.</summary>
    [JsonStringEnumMemberName("changedOnly")]
    ChangedOnly,
}

/// <summary>The sample a draft renders (DEC-089, spec §3): a share of the scenes, chapters or slides, never cut mid-sentence.</summary>
/// <param name="Share">The share in percent: one of <see cref="Shares"/>; 100 renders everything.</param>
/// <param name="Strategy">Which parts are picked.</param>
public sealed record SampleOptions(int Share, SampleStrategy Strategy)
{
    /// <summary>The shares a draft may ask for.</summary>
    public static IReadOnlyList<int> Shares { get; } = [10, 20, 30, 50, 100];

    /// <summary>The default sample: 20 % picked the Smart way (Q14).</summary>
    public static SampleOptions Default { get; } = new(20, SampleStrategy.Smart);

    /// <summary>The most parts a selection names.</summary>
    public const int MaxSelection = 200;

    /// <summary>For <see cref="SampleStrategy.Selected"/>: the parts picked, by their 1-based number; empty otherwise.</summary>
    public IReadOnlyList<int> Selection { get; init; } = [];

    /// <summary>What breaks the rules, or <see langword="null"/> when the sample is valid.</summary>
    /// <returns>A sentence for an error, or <see langword="null"/>.</returns>
    public string? Problem() =>
        !Shares.Contains(Share) ? $"A sample's share is one of {string.Join(", ", Shares)} %, not {Share} %."
        : Selection.Count > MaxSelection ? $"A sample names at most {MaxSelection} parts."
        : Selection.Any(number => number < 1) ? "A sample's parts are numbered from 1."
        : null;
}
