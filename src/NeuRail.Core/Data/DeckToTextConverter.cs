using System.Text;

namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>deck</c> → <c>text</c> converter: the deck's title and file name, then each slide's title and spoken notes,
/// so a Text Output, a model or the Step Inspector can read a deck. Use it through <see cref="BuiltInDataTypes.DeckToText"/>.
/// </summary>
internal sealed class DeckToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Deck.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var package = (DeckPackage)value;
        var text = new StringBuilder("# ").Append(package.Manifest.Deck.Title).Append("\n\n").Append(package.File?.Name ?? (package.DeckPath.Length > 0 ? package.DeckPath : "No file (plan preview)")).Append('\n');
        foreach (var slide in package.Manifest.Slides)
        {
            text.Append("\n## ").Append(slide.Number).Append(". ").Append(slide.Title).Append('\n');
            if (slide.Notes.Spoken is { Length: > 0 } spoken)
            {
                text.Append('\n').Append(spoken).Append('\n');
            }
        }

        return text.ToString();
    }
}
