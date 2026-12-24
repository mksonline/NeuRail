using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>
/// Why a step ran or was reused (DEC-091): <i>Why did this run?</i> in the terminal and the Step Inspector.
/// </summary>
/// <param name="Kind">What decided it.</param>
public sealed record StepWhy(StepWhyKind Kind)
{
    /// <summary>
    /// For <see cref="StepWhyKind.Changed"/>, what differs from the widget's last step: labels such as
    /// <c>property:prompt</c>, <c>input:documents</c>, <c>settings</c>, <c>widget</c>, <c>input-settings</c> or
    /// <c>linked-outputs</c>. Names only, never values, so nothing here needs masking.
    /// </summary>
    public IReadOnlyList<string> Changed { get; init; } = [];
}

/// <summary>What decided whether a step ran or was reused.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StepWhyKind>))]
public enum StepWhyKind
{
    /// <summary>Nothing it depends on changed: its last result was reused.</summary>
    [JsonStringEnumMemberName("cacheHit")]
    CacheHit,

    /// <summary>Something it depends on changed since its last step; <see cref="StepWhy.Changed"/> says what.</summary>
    [JsonStringEnumMemberName("changed")]
    Changed,

    /// <summary>No earlier step of this widget is kept: its first run, or the cache was cleared or expired.</summary>
    [JsonStringEnumMemberName("noEarlierRun")]
    NoEarlierRun,

    /// <summary>The run was started with the step cache off.</summary>
    [JsonStringEnumMemberName("cacheOff")]
    CacheOff,

    /// <summary>It is the target of <i>Run this step</i>, which always runs its target.</summary>
    [JsonStringEnumMemberName("runThisStep")]
    RunThisStep,

    /// <summary>Its result is never reused: it acts outside the run, uses a key or a store, searches Knowledge, owns a frame or sets variables.</summary>
    [JsonStringEnumMemberName("notCacheable")]
    NotCacheable,

    /// <summary>It has a breakpoint, or was stepped into, while the run could pause, so its checkpoints are reached.</summary>
    [JsonStringEnumMemberName("breakpoint")]
    Breakpoint,

    /// <summary>Its linked outputs are pinned sample data, so it didn't run.</summary>
    [JsonStringEnumMemberName("pinned")]
    Pinned,
}
