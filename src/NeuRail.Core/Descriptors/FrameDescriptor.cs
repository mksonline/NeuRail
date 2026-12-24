using System.Text.Json.Serialization;

namespace NeuRail.Core.Descriptors;

/// <summary>
/// How a frame widget (<see cref="Widgets.IFrameWidget"/>, such as For Each) holds its frame, so the editor can draw it
/// and allow the loop-back link without knowing the widget (DEC-074).
/// </summary>
/// <param name="ItemOutput">The id of the output that hands each item to the frame's widgets.</param>
/// <param name="ResultInput">The id of the input the frame's last widget links back into, once per item.</param>
public sealed record FrameDescriptor(string ItemOutput, string ResultInput)
{
    /// <summary>
    /// Whether the owner calls the widgets inside one at a time (<see cref="Widgets.ICallingFrameWidget"/>, DEC-145), so
    /// each of them is a helper with its own two links; otherwise they all run, once per item.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CallsHelpers { get; init; }
}
