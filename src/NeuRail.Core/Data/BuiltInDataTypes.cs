namespace NeuRail.Core.Data;

/// <summary>The data types and converters every NeuRail installation has.</summary>
public static class BuiltInDataTypes
{
    /// <summary><c>text</c>: a <see cref="string"/>.</summary>
    public static DataType Text { get; } = new("text", typeof(string), "Text");

    /// <summary><c>documents</c>: a list of <see cref="Document"/>s.</summary>
    public static DataType Documents { get; } = new("documents", typeof(IReadOnlyList<Document>), "Documents");

    /// <summary>Converts <c>documents</c> to <c>text</c>: the documents' contents joined by a blank line.</summary>
    public static IDataConverter DocumentsToText { get; } = new DocumentsToTextConverter();
}
