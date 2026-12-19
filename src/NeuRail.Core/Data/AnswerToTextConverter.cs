namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>answer</c> → <c>text</c> converter: the answer followed by its sources (<see cref="Answer.ToString"/>).
/// Use it through <see cref="BuiltInDataTypes.AnswerToText"/>.
/// </summary>
internal sealed class AnswerToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Answer.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return ((Answer)value).ToString();
    }
}
