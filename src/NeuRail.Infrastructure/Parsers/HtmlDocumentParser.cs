using System.Net;
using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.DocumentStores;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads saved web pages (<c>.html</c>, <c>.htm</c>, M13.3) into the same Markdown shape as the other parsers: headings as
/// <c>#</c> lines, paragraphs, <c>-</c> list items, tables as Markdown tables, pictures as <c>![alt]()</c> and
/// preformatted text as fenced code. Scripts, styles, navigation, page footers, asides, forms and embedded objects are
/// left out; links keep their text and lose their address. Built in-house with a single forward scan (no regular
/// expressions, no DOM, no network): a page's links, pictures and scripts are never fetched or run.
/// </summary>
public sealed class HtmlDocumentParser : IDocumentParser
{
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "math", "nav", "footer", "aside", "iframe", "object", "canvas", "form", "select", "button", "head",
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "main", "header", "blockquote", "ul", "ol", "dl", "dt", "dd", "figure", "figcaption", "address", "hr", "body", "center", "details", "summary",
    };

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".html", ".htm"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        var raw = await StoreFileReader.DecodeAsync(content, cancellationToken).ConfigureAwait(false);
        return new Document(fileName, Convert(raw, ParserLimits.MaxCharacters));
    }

    /// <summary>Converts a page's HTML to the parsers' Markdown shape, within a character limit.</summary>
    /// <param name="html">The page.</param>
    /// <param name="maxCharacters">The most characters kept.</param>
    /// <returns>The text.</returns>
    internal static string Convert(string html, int maxCharacters)
    {
        var writer = new Writer();
        string? title = null;
        var position = 0;
        while (position < html.Length && writer.Length < maxCharacters)
        {
            var open = html.IndexOf('<', position);
            if (open < 0)
            {
                writer.Text(html[position..]);
                break;
            }

            if (open > position)
            {
                writer.Text(html[position..open]);
            }

            position = open;
            if (Starts(html, position, "<!--"))
            {
                position = After(html, position + 4, "-->");
                continue;
            }

            if (position + 1 < html.Length && html[position + 1] is '!' or '?')
            {
                position = After(html, position + 2, ">");
                continue;
            }

            var closing = position + 1 < html.Length && html[position + 1] == '/';
            var nameStart = position + (closing ? 2 : 1);
            var nameEnd = nameStart;
            while (nameEnd < html.Length && (char.IsAsciiLetterOrDigit(html[nameEnd]) || html[nameEnd] == '-'))
            {
                nameEnd++;
            }

            if (nameEnd == nameStart || !char.IsAsciiLetter(html[nameStart]))
            {
                // A lone "<" is text.
                writer.Text("<");
                position++;
                continue;
            }

            var tagEnd = TagEnd(html, nameEnd);
            var name = html[nameStart..nameEnd].ToLowerInvariant();
            var attributes = html[nameEnd..Math.Max(nameEnd, tagEnd - 1)];
            position = tagEnd;
            if (closing)
            {
                writer.Close(name);
                continue;
            }

            if (name == "title" && title is null)
            {
                var end = CloseTag(html, position, name);
                title = Collapse(WebUtility.HtmlDecode(html[position..end])).Trim();
                position = After(html, end, ">");
                continue;
            }

            if (Skipped.Contains(name))
            {
                if (!attributes.TrimEnd().EndsWith('/'))
                {
                    position = After(html, CloseTag(html, position, name), ">");
                }

                continue;
            }

            if (name == "pre")
            {
                var end = CloseTag(html, position, name);
                writer.Code(Language(attributes) ?? Language(html[position..Math.Min(end, position + 200)]), WebUtility.HtmlDecode(StripTags(html[position..end])));
                position = After(html, end, ">");
                continue;
            }

            writer.Open(name, attributes);
        }

        var text = writer.ToString();
        if (!string.IsNullOrEmpty(title) && !writer.HasTopHeading)
        {
            text = $"# {title}\n\n{text}";
        }

        return text.Length > maxCharacters
            ? $"{text[..maxCharacters]}\n\n[The document is longer than {maxCharacters:N0} characters; the rest was not read.]"
            : text;
    }

    private static bool Starts(string html, int at, string text) => string.CompareOrdinal(html, at, text, 0, text.Length) == 0;

    // The index after the next "end", or the end of the page.
    private static int After(string html, int from, string end)
    {
        var at = html.IndexOf(end, Math.Min(from, html.Length), StringComparison.Ordinal);
        return at < 0 ? html.Length : at + end.Length;
    }

    // The index after a tag's ">", skipping quoted attribute values.
    private static int TagEnd(string html, int from)
    {
        char? quote = null;
        for (var index = from; index < html.Length; index++)
        {
            var character = html[index];
            if (quote is { } open)
            {
                quote = character == open ? null : quote;
            }
            else if (character is '"' or '\'')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index + 1;
            }
        }

        return html.Length;
    }

    // Where the element's closing tag starts, or the end of the page.
    private static int CloseTag(string html, int from, string name)
    {
        var at = html.IndexOf("</" + name, from, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html.Length : at;
    }

    // A code block's language from class="language-x" or "lang-x".
    private static string? Language(string attributes)
    {
        foreach (var prefix in new[] { "language-", "lang-" })
        {
            var at = attributes.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                var end = at + prefix.Length;
                while (end < attributes.Length && (char.IsAsciiLetterOrDigit(attributes[end]) || attributes[end] is '+' or '#' or '-'))
                {
                    end++;
                }

                return end > at + prefix.Length ? attributes[(at + prefix.Length)..end].ToLowerInvariant() : null;
            }
        }

        return null;
    }

    // An attribute's value, quoted or not.
    internal static string? Attribute(string attributes, string name)
    {
        var at = 0;
        while ((at = attributes.IndexOf(name, at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var before = at == 0 || char.IsWhiteSpace(attributes[at - 1]);
            var index = at + name.Length;
            while (index < attributes.Length && char.IsWhiteSpace(attributes[index]))
            {
                index++;
            }

            if (before && index < attributes.Length && attributes[index] == '=')
            {
                index++;
                while (index < attributes.Length && char.IsWhiteSpace(attributes[index]))
                {
                    index++;
                }

                if (index < attributes.Length && attributes[index] is '"' or '\'')
                {
                    var quote = attributes[index];
                    var end = attributes.IndexOf(quote, index + 1);
                    return WebUtility.HtmlDecode(attributes[(index + 1)..(end < 0 ? attributes.Length : end)]);
                }

                var stop = index;
                while (stop < attributes.Length && !char.IsWhiteSpace(attributes[stop]) && attributes[stop] != '/')
                {
                    stop++;
                }

                return WebUtility.HtmlDecode(attributes[index..stop]);
            }

            at = index;
        }

        return null;
    }

    // The text of an HTML fragment without its tags.
    private static string StripTags(string html)
    {
        var text = new StringBuilder(html.Length);
        var inside = false;
        foreach (var character in html)
        {
            if (character == '<')
            {
                inside = true;
            }
            else if (character == '>' && inside)
            {
                inside = false;
            }
            else if (!inside)
            {
                text.Append(character);
            }
        }

        return text.ToString();
    }

    // Runs of white space as one space.
    private static string Collapse(string text)
    {
        var result = new StringBuilder(text.Length);
        var space = false;
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                space = true;
            }
            else
            {
                if (space)
                {
                    result.Append(' ');
                }

                result.Append(character);
                space = false;
            }
        }

        if (space)
        {
            result.Append(' ');
        }

        return result.ToString();
    }

    // Builds the text: inline text with collapsed spaces, block breaks, headings, lists and tables.
    private sealed class Writer
    {
        private readonly StringBuilder _text = new();
        private List<List<StringBuilder>>? _rows;
        private string? _caption;
        private int _tableDepth;
        private int _listDepth;
        private bool _inCaption;

        public int Length => _text.Length;

        public bool HasTopHeading { get; private set; }

        public void Text(string html)
        {
            var text = Collapse(WebUtility.HtmlDecode(html));
            if (text.Length == 0)
            {
                return;
            }

            if (_inCaption)
            {
                _caption += text;
                return;
            }

            if (_rows is { Count: > 0 } rows && rows[^1].Count > 0)
            {
                rows[^1][^1].Append(text.Replace('|', '/'));
                return;
            }

            if (_rows is not null)
            {
                return;
            }

            if (_text.Length == 0 || _text[^1] == '\n' || _text[^1] == ' ')
            {
                text = text.TrimStart();
            }

            _text.Append(text);
        }

        public void Open(string name, string attributes)
        {
            if (_tableDepth > 0 && name is not "table")
            {
                switch (name)
                {
                    case "tr" when _tableDepth == 1:
                        _rows!.Add([]);
                        return;
                    case "td" or "th" when _tableDepth == 1:
                        if (_rows!.Count == 0)
                        {
                            _rows.Add([]);
                        }

                        _rows[^1].Add(new StringBuilder());
                        return;
                    case "caption" when _tableDepth == 1:
                        _inCaption = true;
                        _caption = string.Empty;
                        return;
                    case "br" or "p" or "div" or "li":
                        Text(" ");
                        return;
                    default:
                        return;
                }
            }

            switch (name)
            {
                case "br":
                    Line(1);
                    break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Line(2);
                    _text.Append('#', name[1] - '0').Append(' ');
                    HasTopHeading |= name == "h1";
                    break;
                case "li":
                    Line(1);
                    _text.Append(' ', Math.Max(0, _listDepth - 1) * 2).Append("- ");
                    break;
                case "ul" or "ol":
                    _listDepth++;
                    Line(_listDepth == 1 ? 2 : 1);
                    break;
                case "img":
                    var alt = Collapse(Attribute(attributes, "alt") ?? string.Empty).Trim().Replace(']', ')');
                    if (alt.Length > 0)
                    {
                        Line(2);
                        _text.Append("![").Append(alt).Append("]()");
                        Line(2);
                    }

                    break;
                case "table":
                    _tableDepth++;
                    _rows = [];
                    _caption = null;
                    Line(2);
                    break;
                default:
                    if (Blocks.Contains(name))
                    {
                        Line(2);
                    }

                    break;
            }
        }

        public void Close(string name)
        {
            if (_tableDepth > 0)
            {
                if (name == "caption")
                {
                    _inCaption = false;
                }
                else if (name == "table" && --_tableDepth == 0)
                {
                    WriteTable();
                }

                return;
            }

            switch (name)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Line(2);
                    break;
                case "ul" or "ol":
                    _listDepth = Math.Max(0, _listDepth - 1);
                    Line(_listDepth == 0 ? 2 : 1);
                    break;
                case "li":
                    Line(1);
                    break;
                default:
                    if (Blocks.Contains(name))
                    {
                        Line(2);
                    }

                    break;
            }
        }

        public void Code(string? language, string code)
        {
            if (_tableDepth > 0)
            {
                Text(code);
                return;
            }

            Line(2);
            _text.Append("```").Append(language).Append('\n').Append(code.ReplaceLineEndings("\n").Trim('\n')).Append("\n```");
            Line(2);
        }

        public override string ToString()
        {
            if (_tableDepth > 0)
            {
                WriteTable();
            }

            var lines = _text.ToString().Split('\n').Select(line => line.TrimEnd());
            var result = new StringBuilder();
            var blank = 0;
            foreach (var line in lines)
            {
                blank = line.Length == 0 ? blank + 1 : 0;
                if (blank <= 1)
                {
                    result.Append(line).Append('\n');
                }
            }

            return result.ToString().Trim('\n');
        }

        private void Line(int newlines)
        {
            while (_text.Length > 0 && _text[^1] == ' ')
            {
                _text.Length--;
            }

            if (_text.Length == 0)
            {
                return;
            }

            var have = 0;
            for (var index = _text.Length - 1; index >= 0 && _text[index] == '\n' && have < newlines; index--)
            {
                have++;
            }

            _text.Append('\n', newlines - have);
        }

        private void WriteTable()
        {
            var rows = (_rows ?? [])
                .Select(row => (IReadOnlyList<string>)[.. row.Select(cell => cell.ToString().Trim())])
                .Where(row => row.Any(cell => cell.Length > 0))
                .ToList();
            _rows = null;
            _tableDepth = 0;
            _inCaption = false;
            if (!string.IsNullOrWhiteSpace(_caption))
            {
                Line(2);
                _text.Append(_caption.Trim());
            }

            if (rows.Count > 0)
            {
                Line(2);
                var text = new DocumentText(int.MaxValue);
                MarkdownTable.Write(text, rows);
                _text.Append(text.ToString());
            }

            Line(2);
        }
    }
}
