using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>
/// A widget didn't run: a widget it depends on failed or was skipped (<see cref="SkipKind.Blocked"/>), or the run went
/// down another branch (<see cref="SkipKind.NotTaken"/>, DEC-074).
/// </summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Reason">Why it was skipped, written for the user.</param>
public sealed record WidgetSkipped(string WidgetId, string Reason) : RunEvent
{
    /// <summary>Why the widget was skipped; a not-taken skip doesn't fail the run. Left out of JSON when blocked, as before.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SkipKind Kind { get; init; } = SkipKind.Blocked;
}

/// <summary>Why a widget was skipped.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SkipKind>))]
public enum SkipKind
{
    /// <summary>A widget it needs failed or was skipped, so it couldn't run; the run fails.</summary>
    [JsonStringEnumMemberName("blocked")]
    Blocked,

    /// <summary>
    /// Every link it depends on comes from a branch the run didn't take, such as the No exit of an If / Else whose
    /// condition was yes. The run goes on and can still succeed.
    /// </summary>
    [JsonStringEnumMemberName("notTaken")]
    NotTaken,
}
