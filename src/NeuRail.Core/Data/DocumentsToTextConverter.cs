namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>documents</c> → <c>text</c> converter: the documents' contents joined by a blank line, so a Document
/// Loader can feed any text input. Use it through <see cref="BuiltInDataTypes.DocumentsToText"/>.
/// </summary>
internal sealed class DocumentsToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Documents.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return string.Join("\n\n", ((IReadOnlyList<Document>)value).Select(document => document.Content));
    }
}
