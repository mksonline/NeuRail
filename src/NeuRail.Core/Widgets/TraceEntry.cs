using System.Text.Json.Serialization;

namespace NeuRail.Core.Widgets;

/// <summary>What a trace entry tells (spec §5.8): the Live Terminal (M12) colours and filters by it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TraceKind>))]
public enum TraceKind
{
    /// <summary>A step of the widget's own work, such as "started" or "finished".</summary>
    [JsonStringEnumMemberName("step")]
    Step,

    /// <summary>Something the widget received.</summary>
    [JsonStringEnumMemberName("input")]
    Input,

    /// <summary>Something the widget produced.</summary>
    [JsonStringEnumMemberName("output")]
    Output,

    /// <summary>A choice the widget made, such as which sources to ask or which links to join on.</summary>
    [JsonStringEnumMemberName("decision")]
    Decision,

    /// <summary>A query the widget ran, with parameter names (values redacted per sensitivity).</summary>
    [JsonStringEnumMemberName("query")]
    Query,

    /// <summary>Something likely wrong that didn't stop the widget.</summary>
    [JsonStringEnumMemberName("warning")]
    Warning,

    /// <summary>The widget waits for the user (M12: a breakpoint or a question).</summary>
    [JsonStringEnumMemberName("needsYou")]
    NeedsYou,

    /// <summary>Anything else worth showing, such as the context pack sent to a model.</summary>
    [JsonStringEnumMemberName("info")]
    Info,
}

/// <summary>
/// One line of a widget's trace (DEC-070, spec §5.8): what it did, with a few details. Details never hold secrets or
/// Confidential values: widgets mask them before tracing, and the engine redacts the run's secrets again.
/// </summary>
/// <param name="Kind">What the entry tells.</param>
/// <param name="Message">One line, at most <see cref="MaxMessageLength"/> characters.</param>
/// <param name="Details">Named details, at most <see cref="MaxDetails"/>, each at most <see cref="MaxDetailLength"/> characters.</param>
public sealed record TraceEntry(TraceKind Kind, string Message, IReadOnlyDictionary<string, string>? Details = null)
{
    /// <summary>The longest message kept; a longer one is cut with an ellipsis.</summary>
    public const int MaxMessageLength = 500;

    /// <summary>The most details kept.</summary>
    public const int MaxDetails = 20;

    /// <summary>The longest detail value kept (a context pack fits); a longer one is cut with an ellipsis.</summary>
    public const int MaxDetailLength = 8_000;

    /// <summary>The most entries a run keeps (plan §7); later ones are dropped after one warning entry.</summary>
    public const int MaxPerRun = 2_000;

    /// <summary>A trace entry cut to the limits.</summary>
    /// <param name="kind">What the entry tells.</param>
    /// <param name="message">The line.</param>
    /// <param name="details">The details, or <see langword="null"/>.</param>
    /// <returns>The entry.</returns>
    public static TraceEntry Create(TraceKind kind, string message, IReadOnlyDictionary<string, string>? details = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var kept = details?.Take(MaxDetails).ToDictionary(pair => Cut(pair.Key, 100), pair => Cut(pair.Value ?? string.Empty, MaxDetailLength), StringComparer.Ordinal);
        return new TraceEntry(kind, Cut(message, MaxMessageLength), kept is { Count: > 0 } ? kept : null);
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";
}
