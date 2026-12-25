using System.Text.Json.Serialization;

namespace NeuRail.Core.Widgets;

/// <summary>
/// What a widget asks the user to allow before it does it (R7.7, <see cref="IWidgetContext.RequestApprovalAsync"/>): one
/// call of one tool. The user sees exactly these inputs, so the widget must do exactly this and nothing else.
/// </summary>
/// <param name="Name">What would be called: the tool's name.</param>
/// <param name="Inputs">Every input with its whole value, as it would be sent.</param>
public sealed record ApprovalRequest(string Name, IReadOnlyDictionary<string, string> Inputs)
{
    /// <summary>What it is for, in the administrator's words; <see langword="null"/> or empty when they wrote nothing.</summary>
    public string? Description { get; init; }

    /// <summary>Whether an administrator says it changes nothing.</summary>
    public bool OnlyReads { get; init; }

    /// <summary>Whether it may send something over the network; yes when nobody says.</summary>
    public bool MayUseNetwork { get; init; } = true;
}

/// <summary>What came of an <see cref="ApprovalRequest"/>. Only <see cref="Allowed"/> is a yes, and only for that one request.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApprovalAnswer>))]
public enum ApprovalAnswer
{
    /// <summary>This run has nobody to ask, which counts as no. It is the default value, so a forgotten answer is a no.</summary>
    [JsonStringEnumMemberName("nobodyToAsk")]
    NobodyToAsk,

    /// <summary>The person who started the run allowed it.</summary>
    [JsonStringEnumMemberName("allowed")]
    Allowed,

    /// <summary>The person who started the run refused it.</summary>
    [JsonStringEnumMemberName("refused")]
    Refused,

    /// <summary>Nobody answered in time, which counts as no; the run goes on.</summary>
    [JsonStringEnumMemberName("timedOut")]
    TimedOut,

    /// <summary>It holds a secret of the run, so it can't be shown as it is; it was refused without asking.</summary>
    [JsonStringEnumMemberName("notShowable")]
    NotShowable,
}
