using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>A short text preview of a widget's output, shown in the run panel.</summary>
/// <param name="PortId">The output port id, for example <c>response</c>.</param>
/// <param name="DataType">The output's data type id, for example <c>text</c>.</param>
/// <param name="Text">
/// The output as text, ending in "…" when it was shortened; empty when the data type has no text form. It is untrusted
/// content: encode it when displaying it.
/// </param>
public sealed record OutputPreview(string PortId, string DataType, string Text)
{
    /// <summary>
    /// The artifact id of the file the output links to (DEC-099), so the run panel can offer its download; <see langword="null"/>
    /// for any other output.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FileId { get; init; }
}
