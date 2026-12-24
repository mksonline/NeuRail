using System.Text.Json.Serialization;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Runs;

/// <summary>
/// A widget asks the person who started the run whether it may do something (R7.7), and waits. It is not a breakpoint:
/// step and continue don't answer it. The next event about it is <see cref="ApprovalAnswered"/>.
/// </summary>
/// <param name="WidgetId">The widget that asks.</param>
/// <param name="Id">The question; an answer names it, so an answer never counts for another one.</param>
/// <param name="Name">What would be called: the tool's name.</param>
/// <param name="Inputs">Exactly what would be sent, whole. A stored run doesn't keep the values.</param>
public sealed record ApprovalRequested(string WidgetId, string Id, string Name, IReadOnlyDictionary<string, string> Inputs) : RunEvent
{
    /// <summary>What it is for, in the administrator's words.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; init; }

    /// <summary>Whether an administrator says it changes nothing.</summary>
    public bool OnlyReads { get; init; }

    /// <summary>Whether it may send something over the network.</summary>
    public bool MayUseNetwork { get; init; } = true;

    /// <summary>The frame item it is asked in, from 0; <see langword="null"/> outside a frame.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Item { get; init; }
}

/// <summary>What came of an <see cref="ApprovalRequested"/>; the run goes on.</summary>
/// <param name="WidgetId">The widget that asked.</param>
/// <param name="Id">The question.</param>
/// <param name="Answer">The answer.</param>
public sealed record ApprovalAnswered(string WidgetId, string Id, ApprovalAnswer Answer) : RunEvent;
