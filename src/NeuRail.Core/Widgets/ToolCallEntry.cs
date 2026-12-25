using System.Text.Json.Serialization;

namespace NeuRail.Core.Widgets;

/// <summary>
/// A call a widget's model makes, as the terminal shows it while it happens (R7.8,
/// <see cref="IWidgetContext.ReportToolCall"/>): reported when it starts and again, with the same id, when it ends. The
/// engine cuts and redacts the texts, and masks them when the step's data is Confidential.
/// </summary>
/// <param name="Id">The call, the same in both reports.</param>
/// <param name="Tool">The name the model called; it may be one that isn't offered.</param>
/// <param name="State">Where the call is.</param>
public sealed record ToolCallEntry(string Id, string Tool, ToolCallState State)
{
    /// <summary>The inputs, by name; empty when the call didn't fit what the tool takes.</summary>
    public IReadOnlyDictionary<string, string> Inputs { get; init; } = new Dictionary<string, string>();

    /// <summary>What came back, or why it failed or was refused; <see langword="null"/> while it runs.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Result { get; init; }

    /// <summary>How long the call itself took, without waiting for an answer; <see langword="null"/> when it didn't run.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ElapsedMilliseconds { get; init; }
}

/// <summary>Where a <see cref="ToolCallEntry"/> is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ToolCallState>))]
public enum ToolCallState
{
    /// <summary>The model asked for it; it runs next, or waits for the user's answer.</summary>
    [JsonStringEnumMemberName("started")]
    Started,

    /// <summary>It ran and gave a result.</summary>
    [JsonStringEnumMemberName("succeeded")]
    Succeeded,

    /// <summary>It ran and failed, or its inputs didn't fit; the model was told why.</summary>
    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>It didn't run: it isn't on the widget's list, the user said no, or a budget was used up.</summary>
    [JsonStringEnumMemberName("refused")]
    Refused,
}
