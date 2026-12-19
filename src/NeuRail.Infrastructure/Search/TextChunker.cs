using System.Text;
using System.Text.RegularExpressions;

namespace NeuRail.Infrastructure.Search;

/// <summary>A passage cut from a document by <see cref="TextChunker"/>.</summary>
/// <param name="Text">The passage, with its section heading first when it has one.</param>
/// <param name="Location">Where in the file: <c>Page 3</c>, <c>Slide 4</c>, <c>Rows 1–20</c> or <c>Sheet: Q3, rows 1–20</c>; <see langword="null"/> when unknown.</param>
public sealed record TextChunk(string Text, string? Location);

/// <summary>
/// Splits a parser's text into passages for the search index by its structure (R2.2): the page and slide marks the PDF
/// and PowerPoint parsers write, sheets, Markdown headings, paragraphs, and table rows. Passages of prose overlap a
/// little so a sentence cut at a boundary is still found; table passages repeat the header row instead.
/// </summary>
public static partial class TextChunker
{
    /// <summary>The length a prose passage aims for, in characters.</summary>
    public const int TargetLength = 1200;

    /// <summary>How much of a passage's end starts the next one, in characters.</summary>
    public const int Overlap = 200;

    /// <summary>The most table rows in one passage.</summary>
    public const int RowsPerChunk = 25;

    /// <summary>Splits a document's text.</summary>
    /// <param name="text">The text, as a parser produced it.</param>
    /// <returns>The passages, in order.</returns>
    public static IReadOnlyList<TextChunk> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var state = new State();
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (PageMark().Match(line) is { Success: true } page)
            {
                state.Flush();
                state.Place = "Page " + page.Groups[1].Value;
                state.Heading = null;
            }
            else if (SlideMark().Match(line) is { Success: true } slide)
            {
                state.Flush();
                state.Place = "Slide " + slide.Groups[1].Value;
                state.Heading = null;
            }
            else if (SheetMark().Match(line) is { Success: true } sheet)
            {
                state.Flush();
                state.Sheet = sheet.Groups[1].Value.Trim();
                state.Place = null;
                state.Heading = null;
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                state.Flush();
                state.Heading = heading.Groups[1].Value.Trim();
            }
            else if (line.StartsWith('|'))
            {
                state.Flush();
                var table = new List<string>();
                while (index < lines.Length && lines[index].StartsWith('|'))
                {
                    table.Add(lines[index++]);
                }

                index--;
                state.AddTable(table);
            }
            else
            {
                state.AddLine(line);
            }
        }

        state.Flush();
        return state.Chunks;
    }

    [GeneratedRegex(@"^\[Page (\d+)\b")]
    private static partial Regex PageMark();

    [GeneratedRegex(@"^## Slide (\d+)\b")]
    private static partial Regex SlideMark();

    [GeneratedRegex(@"^## Sheet: (.+?)( \(hidden\))?$")]
    private static partial Regex SheetMark();

    [GeneratedRegex(@"^#{1,6} (.+)$")]
    private static partial Regex Heading();

    private sealed class State
    {
        private readonly StringBuilder _prose = new();

        public List<TextChunk> Chunks { get; } = [];

        public string? Place { get; set; }

        public string? Sheet { get; set; }

        public string? Heading { get; set; }

        public void AddLine(string line)
        {
            if (line.Length == 0 && _prose.Length > 0 && _prose[^1] == '\n' && _prose.Length > TargetLength)
            {
                // A paragraph ends past the target: cut here, and start the next passage with the end of this one.
                var tail = Tail(_prose.ToString());
                Flush();
                _prose.Append(tail);
                return;
            }

            _prose.Append(line).Append('\n');
            while (_prose.Length > TargetLength * 2)
            {
                // One paragraph longer than two passages: cut it at a sentence or a space.
                var text = _prose.ToString();
                var cut = Cut(text, TargetLength);
                Emit(text[..cut], Place);
                _prose.Clear().Append(Tail(text[..cut])).Append(text[cut..]);
            }
        }

        public void AddTable(List<string> rows)
        {
            var hasHeader = rows.Count >= 2 && rows[1].Replace(" ", string.Empty, StringComparison.Ordinal).Trim('|').Split('|').All(cell => cell == "---");
            var header = hasHeader ? rows[..2] : [];
            var body = hasHeader ? rows[2..] : rows;
            for (var start = 0; start < body.Count; start += RowsPerChunk)
            {
                var part = body.Skip(start).Take(RowsPerChunk).ToList();
                var rowsText = $"rows {start + 1}–{start + part.Count}";
                var location = Sheet is not null ? $"Sheet: {Sheet}, {rowsText}"
                    : Place is not null ? $"{Place}, {rowsText}"
                    : char.ToUpperInvariant(rowsText[0]) + rowsText[1..];
                Emit(string.Join('\n', header.Concat(part)), location);
            }
        }

        public void Flush()
        {
            if (_prose.ToString().Trim().Length > 0)
            {
                Emit(_prose.ToString(), Place);
            }

            _prose.Clear();
        }

        private void Emit(string body, string? location)
        {
            body = body.Trim();
            if (body.Length == 0)
            {
                return;
            }

            var text = Heading is null ? body : Heading + "\n\n" + body;
            if (location is { Length: > Data.SearchChunk.MaxLocationLength })
            {
                location = location[..Data.SearchChunk.MaxLocationLength];
            }

            Chunks.Add(new TextChunk(text, location));
        }

        private static string Tail(string text)
        {
            if (text.Length <= Overlap)
            {
                return text;
            }

            var start = text.Length - Overlap;
            var space = text.IndexOf(' ', start);
            return space < 0 ? text[start..] : text[(space + 1)..];
        }

        private static int Cut(string text, int length)
        {
            var sentence = text.LastIndexOf(". ", length, StringComparison.Ordinal);
            if (sentence > length / 2)
            {
                return sentence + 2;
            }

            var space = text.LastIndexOf(' ', length);
            return space > length / 2 ? space + 1 : length;
        }
    }
}
