namespace NeuRail.Core.Data;

/// <summary>The data types and converters every NeuRail installation has.</summary>
public static class BuiltInDataTypes
{
    /// <summary><c>text</c>: a <see cref="string"/>.</summary>
    public static DataType Text { get; } = new("text", typeof(string), "Text");

    /// <summary><c>documents</c>: a list of <see cref="Document"/>s.</summary>
    public static DataType Documents { get; } = new("documents", typeof(IReadOnlyList<Document>), "Documents");

    /// <summary><c>knowledge</c>: a <see cref="Data.Knowledge"/>, what to search in a store's index.</summary>
    public static DataType Knowledge { get; } = new("knowledge", typeof(Knowledge), "Knowledge");

    /// <summary><c>answer</c>: an <see cref="Data.Answer"/>, text with its citations.</summary>
    public static DataType Answer { get; } = new("answer", typeof(Answer), "Answer");

    /// <summary>Converts <c>answer</c> to <c>text</c>: the answer followed by its sources.</summary>
    public static IDataConverter AnswerToText { get; } = new AnswerToTextConverter();

    /// <summary>Converts <c>documents</c> to <c>text</c>: the documents' contents joined by a blank line.</summary>
    public static IDataConverter DocumentsToText { get; } = new DocumentsToTextConverter();
}
