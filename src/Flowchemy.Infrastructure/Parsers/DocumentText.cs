using System.Text;

namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Builds a parsed document's text up to a character limit, so a huge or hostile file can't fill the server's memory
/// (R1.56). Once the limit is reached, further text is dropped and <see cref="ToString"/> ends with a note that says so.
/// </summary>
internal sealed class DocumentText(int maxCharacters)
{
    private readonly StringBuilder _text = new();

    /// <summary>Whether the limit is reached; parsers stop reading once it is.</summary>
    public bool IsFull { get; private set; }

    /// <summary>Appends text, cutting it at the limit.</summary>
    public DocumentText Append(string? text)
    {
        if (IsFull || string.IsNullOrEmpty(text))
        {
            return this;
        }

        var room = maxCharacters - _text.Length;
        if (text.Length > room)
        {
            _text.Append(text.AsSpan(0, Math.Max(room, 0)));
            IsFull = true;
        }
        else
        {
            _text.Append(text);
        }

        return this;
    }

    /// <summary>Appends text and a line break.</summary>
    public DocumentText AppendLine(string? text = null) => Append(text).Append("\n");

    /// <summary>Starts a new paragraph: a blank line unless the text is empty or already ends with one.</summary>
    public DocumentText Paragraph()
    {
        if (_text.Length == 0)
        {
            return this;
        }

        var end = _text.Length;
        var newlines = end >= 2 && _text[end - 1] == '\n' && _text[end - 2] == '\n' ? 2 : end >= 1 && _text[end - 1] == '\n' ? 1 : 0;
        return Append(new string('\n', 2 - newlines));
    }

    /// <summary>The text, with surrounding blank lines trimmed and a note when the limit cut it short.</summary>
    public override string ToString()
    {
        var text = _text.ToString().Trim('\n');
        return IsFull ? $"{text}\n\n[The document is longer than {maxCharacters:N0} characters; the rest was not read.]" : text;
    }
}
