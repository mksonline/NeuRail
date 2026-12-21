using System.Globalization;

namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>file</c> → <c>text</c> converter: the file's name, size and kind (<c>steering-q3.pptx (1.2 MB)</c>),
/// so a Text Output, a model or the Step Inspector can name a file. Use it through <see cref="BuiltInDataTypes.FileToText"/>.
/// </summary>
internal sealed class FileToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.File.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var file = (FileLink)value;
        return $"{file.Name} ({Size(file.Size)})";
    }

    /// <summary>A size in bytes for people: <c>950 bytes</c>, <c>12.4 KB</c>, <c>1.2 MB</c>.</summary>
    /// <param name="bytes">The size.</param>
    /// <returns>The text.</returns>
    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
    };
}
