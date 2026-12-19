namespace NeuRail.Core.Descriptors;

/// <summary>
/// How a frame widget (<see cref="Widgets.IFrameWidget"/>, such as For Each) holds its frame, so the editor can draw it
/// and allow the loop-back link without knowing the widget (DEC-074).
/// </summary>
/// <param name="ItemOutput">The id of the output that hands each item to the frame's widgets.</param>
/// <param name="ResultInput">The id of the input the frame's last widget links back into, once per item.</param>
public sealed record FrameDescriptor(string ItemOutput, string ResultInput);
