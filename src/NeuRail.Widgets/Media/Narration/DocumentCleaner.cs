using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>What a block of a document is.</summary>
internal enum BlockKind
{
    /// <summary>Running text.</summary>
    Paragraph,

    /// <summary>A heading inside a chapter (said as a sentence after a pause).</summary>
    Heading,

    /// <summary>A list item.</summary>
    ListItem,

    /// <summary>A table (spoken as one or two sentences).</summary>
    Table,

    /// <summary>A figure or picture with a caption.</summary>
    Figure,

    /// <summary>A code block.</summary>
    Code,

    /// <summary>A formula.</summary>
    Formula,
}

/// <summary>One block of a cleaned document.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">Its text (a caption for a table or figure, the code for code).</param>
/// <param name="Page">The page it is on, or 0 when the document has no pages.</param>
internal sealed record DocBlock(BlockKind Kind, string Text, int Page)
{
    /// <summary>A heading's level, 1 for the highest.</summary>
    public int Level { get; init; }

    /// <summary>A table's rows, the header first.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];

    /// <summary>A code block's language, or null.</summary>
    public string? Language { get; init; }
}

/// <summary>One chapter of a cleaned document.</summary>
/// <param name="Title">Its title.</param>
/// <param name="Blocks">Its blocks, in order.</param>
internal sealed record DocChapter(string Title, IReadOnlyList<DocBlock> Blocks)
{
    /// <summary>The slide it is, for a PowerPoint document.</summary>
    public int? Slide { get; init; }
}

/// <summary>How much clean-up left out (FCH8406).</summary>
internal sealed class CleanupCounts
{
    /// <summary>Running header and footer lines.</summary>
    public int HeadersFooters { get; set; }

    /// <summary>Page-number lines.</summary>
    public int PageNumbers { get; set; }

    /// <summary>Table-of-contents lines.</summary>
    public int Contents { get; set; }

    /// <summary>Footnote markers and definitions.</summary>
    public int Footnotes { get; set; }

    /// <summary>Web addresses.</summary>
    public int Links { get; set; }

    /// <summary>Repeated paragraphs after their first.</summary>
    public int Repeats { get; set; }

    /// <summary>Scanned pages with no text.</summary>
    public int Scanned { get; set; }

    /// <summary>Pictures without a description, skipped as decorative.</summary>
    public int Decorative { get; set; }

    /// <summary>What was left out, in words, or null for nothing.</summary>
    /// <returns>The summary.</returns>
    public string? Describe()
    {
        var parts = new List<string>();
        void Add(int count, string one, string many)
        {
            if (count > 0)
            {
                parts.Add($"{count} {(count == 1 ? one : many)}");
            }
        }

        Add(HeadersFooters, "running header or footer line", "running header and footer lines");
        Add(PageNumbers, "page number", "page numbers");
        Add(Contents, "contents line", "contents lines");
        Add(Footnotes, "footnote marker", "footnote markers and notes");
        Add(Links, "web address", "web addresses");
        Add(Repeats, "repeated paragraph", "repeated paragraphs");
        Add(Decorative, "picture without a description", "pictures without a description");
        Add(Scanned, "scanned page without text", "scanned pages without text");
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }
}

/// <summary>A document cleaned up and cut into chapters.</summary>
/// <param name="Title">The document's title: its first top heading, else its file name.</param>
/// <param name="Chapters">The chapters, in order.</param>
/// <param name="Counts">What clean-up left out.</param>
/// <param name="HasPages">Whether the document has pages (a PDF).</param>
/// <param name="HasSlides">Whether it has slides (a PowerPoint file).</param>
/// <param name="HeadingsFound">Whether chapters came from headings.</param>
internal sealed record CleanedDocument(string Title, IReadOnlyList<DocChapter> Chapters, CleanupCounts Counts, bool HasPages, bool HasSlides, bool HeadingsFound);

/// <summary>
/// Cleans a parsed document for listening and cuts it into chapters (spec "From a document", M13.3 plan §4): running
/// headers and footers, page numbers, contents, footnote markers, web addresses and repeated boilerplate are left out;
/// wrapped lines and hyphenation are joined; headings make chapters; tables, figures, code and formulas become blocks of
/// their own. It reads the text NeuRail's document parsers give: <c>[Page N]</c> markers from PDFs, <c>#</c> headings
/// and Markdown tables from Word, Markdown and HTML, <c>## Slide N</c> and <c>Speaker notes:</c> from PowerPoint.
/// </summary>
internal static partial class DocumentCleaner
{
    /// <summary>The most chapters a document is cut into; later headings stay inside the last chapter.</summary>
    public const int MaxChapters = 300;

    /// <summary>Cleans a document.</summary>
    /// <param name="content">The parsed text.</param>
    /// <param name="fileName">The file's name.</param>
    /// <returns>The cleaned document.</returns>
    public static CleanedDocument Clean(string content, string fileName)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        var counts = new CleanupCounts();
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        var pages = Pages(lines, counts);
        var hasPages = pages.Count > 1 || pages.Any(page => page.Number > 0);
        if (pages.Count >= 3)
        {
            DropRunningLines(pages, counts);
        }

        var marked = lines.Any(line => MarkdownHeadingPattern().IsMatch(line.Trim()));
        var blocks = Blocks(pages, extension == ".pdf", extension == ".pptx", marked, counts);
        blocks = DropRepeats(blocks, counts);
        var hasSlides = extension == ".pptx" && blocks.Any(block => block.Kind == BlockKind.Heading && SlidePattern().IsMatch(block.Text));
        var fallbackTitle = Pretty(Path.GetFileNameWithoutExtension(fileName));
        return hasSlides ? Slides(blocks, fallbackTitle, counts) : Chapters(blocks, fallbackTitle, counts, hasPages);
    }

    // The pages: lines between [Page N] markers; a scanned-page note counts and is dropped. No markers: one page 0.
    private static List<(int Number, List<string> Lines)> Pages(string[] lines, CleanupCounts counts)
    {
        var pages = new List<(int Number, List<string> Lines)> { (0, []) };
        foreach (var line in lines)
        {
            if (PageMarkerPattern().Match(line.Trim()) is { Success: true } marker)
            {
                var number = int.Parse(marker.Groups["n"].Value, CultureInfo.InvariantCulture);
                if (marker.Groups["scan"].Success)
                {
                    counts.Scanned++;
                }

                if (pages.Count == 1 && pages[0].Lines.All(string.IsNullOrWhiteSpace))
                {
                    pages.Clear();
                }

                pages.Add((number, []));
                continue;
            }

            pages[^1].Lines.Add(line);
        }

        return pages;
    }

    // Lines at the top or bottom of at least half the pages (and 3), digits ignored, are running headers and footers.
    private static void DropRunningLines(List<(int Number, List<string> Lines)> pages, CleanupCounts counts)
    {
        static IEnumerable<int> Edges(List<string> lines)
        {
            var filled = lines.Select((line, index) => (line, index)).Where(item => item.line.Trim().Length > 0).Select(item => item.index).ToList();
            return filled.Take(2).Concat(filled.TakeLast(2)).Distinct();
        }

        var pagesPerKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, lines) in pages)
        {
            foreach (var key in Edges(lines).Select(index => Key(lines[index])).Distinct())
            {
                pagesPerKey[key] = pagesPerKey.GetValueOrDefault(key) + 1;
            }
        }

        var needed = Math.Max(3, (pages.Count + 1) / 2);
        var running = pagesPerKey.Where(pair => pair.Value >= needed && pair.Key.Length > 0).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (_, lines) in pages)
        {
            foreach (var index in Edges(lines).Where(index => running.Contains(Key(lines[index]))).OrderDescending().ToList())
            {
                if (PageNumberPattern().IsMatch(lines[index].Trim()))
                {
                    counts.PageNumbers++;
                }
                else
                {
                    counts.HeadersFooters++;
                }

                lines[index] = string.Empty;
            }
        }
    }

    private static string Key(string line) => DigitsPattern().Replace(SpacesPattern().Replace(line.Trim().ToLowerInvariant(), " "), "#");

    // The blocks, in order, with their pages.
    private static List<DocBlock> Blocks(List<(int Number, List<string> Lines)> pages, bool pdf, bool linePerParagraph, bool marked, CleanupCounts counts)
    {
        var blocks = new List<DocBlock>();
        var paragraph = new StringBuilder();
        var paragraphPage = 0;
        var inContents = false;
        string? pendingCaption = null;

        void Flush()
        {
            if (paragraph.Length > 0)
            {
                var text = Inline(paragraph.ToString(), counts);
                if (text.Length > 0)
                {
                    blocks.Add(new DocBlock(BlockKind.Paragraph, text, paragraphPage));
                }

                paragraph.Clear();
            }
        }

        foreach (var (number, lines) in pages)
        {
            var longest = lines.Count == 0 ? 0 : lines.Max(line => line.Trim().Length);
            for (var index = 0; index < lines.Count; index++)
            {
                var raw = lines[index];
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    Flush();
                    continue;
                }

                // Fenced code and $$ formulas.
                if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
                {
                    Flush();
                    var fence = line[..3];
                    var language = line[3..].Trim();
                    var code = new List<string>();
                    while (++index < lines.Count && !lines[index].Trim().StartsWith(fence, StringComparison.Ordinal))
                    {
                        code.Add(lines[index]);
                    }

                    blocks.Add(new DocBlock(BlockKind.Code, string.Join('\n', code), number) { Language = language.Length is > 0 and <= 20 ? language : null });
                    continue;
                }

                if (line.StartsWith("$$", StringComparison.Ordinal))
                {
                    Flush();
                    var formula = new StringBuilder(line[2..]);
                    while (!formula.ToString().Contains("$$", StringComparison.Ordinal) && ++index < lines.Count)
                    {
                        formula.Append(' ').Append(lines[index].Trim());
                    }

                    blocks.Add(new DocBlock(BlockKind.Formula, formula.ToString().Replace("$$", string.Empty, StringComparison.Ordinal).Trim(), number));
                    continue;
                }

                // Tables: consecutive lines that start and end with a bar.
                if (line.StartsWith('|') && line.EndsWith('|') && line.Length > 2)
                {
                    Flush();
                    var rows = new List<IReadOnlyList<string>>();
                    for (; index < lines.Count && lines[index].Trim() is { Length: > 2 } row && row.StartsWith('|') && row.EndsWith('|'); index++)
                    {
                        if (!SeparatorRowPattern().IsMatch(row))
                        {
                            rows.Add(Cells(row));
                        }
                    }

                    index--;
                    blocks.Add(new DocBlock(BlockKind.Table, pendingCaption ?? string.Empty, number) { Rows = rows });
                    pendingCaption = null;
                    continue;
                }

                // Markers and dropped lines.
                if (FootnoteDefinitionPattern().IsMatch(line))
                {
                    counts.Footnotes++;
                    continue;
                }

                if (PageNumberPattern().IsMatch(line) && (pdf || line.StartsWith("page", StringComparison.OrdinalIgnoreCase)))
                {
                    counts.PageNumbers++;
                    continue;
                }

                if (LeaderPattern().IsMatch(line))
                {
                    counts.Contents++;
                    continue;
                }

                if (ShapeMarkerPattern().Match(line) is { Success: true } shape)
                {
                    Flush();
                    if (shape.Groups["kind"].Value.Equals("Picture", StringComparison.OrdinalIgnoreCase))
                    {
                        if (shape.Groups["alt"].Value.Trim() is { Length: > 0 } alt && NarrationSpeech.WordCount(alt) >= 2)
                        {
                            blocks.Add(new DocBlock(BlockKind.Figure, alt, number));
                        }
                        else
                        {
                            counts.Decorative++;
                        }
                    }
                    else if (shape.Groups["kind"].Value is "title" or "ctrTitle")
                    {
                        blocks.Add(new DocBlock(BlockKind.Heading, "\u0001title", number) { Level = 99 }); // the next line is the slide's title
                    }

                    continue;
                }

                if (line.Equals("Speaker notes:", StringComparison.Ordinal))
                {
                    Flush();
                    blocks.Add(new DocBlock(BlockKind.Heading, "\u0001notes", number) { Level = 99 });
                    continue;
                }

                // Headings.
                if (MarkdownHeadingPattern().Match(line) is { Success: true } heading)
                {
                    Flush();
                    var text = Inline(heading.Groups["text"].Value, counts);
                    inContents = ContentsPattern().IsMatch(text);
                    if (inContents)
                    {
                        counts.Contents++;
                    }
                    else if (text.Length > 0)
                    {
                        blocks.Add(new DocBlock(BlockKind.Heading, text, number) { Level = heading.Groups["hashes"].Value.Length });
                    }

                    continue;
                }

                if (!marked && paragraph.Length == 0 && PlainHeading(lines, index) is { } level)
                {
                    Flush();
                    inContents = ContentsPattern().IsMatch(line);
                    if (inContents)
                    {
                        counts.Contents++;
                    }
                    else
                    {
                        blocks.Add(new DocBlock(BlockKind.Heading, Inline(line, counts), number) { Level = level });
                    }

                    continue;
                }

                if (inContents)
                {
                    counts.Contents++;
                    continue;
                }

                // Figures, captions and list items.
                if (ImagePattern().Match(line) is { Success: true } image)
                {
                    Flush();
                    if (NarrationSpeech.WordCount(image.Groups["alt"].Value) >= 2)
                    {
                        blocks.Add(new DocBlock(BlockKind.Figure, image.Groups["alt"].Value.Trim(), number));
                    }
                    else
                    {
                        counts.Decorative++;
                    }

                    continue;
                }

                if (FigurePattern().Match(line) is { Success: true } figure)
                {
                    Flush();
                    blocks.Add(new DocBlock(BlockKind.Figure, Inline(line, counts), number) { Language = figure.Groups["name"].Value });
                    continue;
                }

                if (TableCaptionPattern().IsMatch(line) && index + 1 < lines.Count)
                {
                    Flush();
                    pendingCaption = Inline(line, counts);
                    if (!(lines.Skip(index + 1).FirstOrDefault(next => next.Trim().Length > 0)?.Trim().StartsWith('|') ?? false))
                    {
                        blocks.Add(new DocBlock(BlockKind.Paragraph, pendingCaption, number));
                        pendingCaption = null;
                    }

                    continue;
                }

                if (ListItemPattern().Match(line) is { Success: true } item)
                {
                    Flush();
                    var text = Inline(item.Groups["text"].Value, counts);
                    if (text.Length > 0)
                    {
                        blocks.Add(new DocBlock(BlockKind.ListItem, text, number));
                    }

                    continue;
                }

                // Running text: wrapped lines joined, hyphenation removed.
                if (paragraph.Length == 0)
                {
                    paragraphPage = number;
                }
                else if (paragraph[^1] == '-' && line.Length > 0 && char.IsLower(line[0]) && paragraph.Length > 1 && char.IsLetter(paragraph[^2]))
                {
                    paragraph.Length--;
                }
                else
                {
                    paragraph.Append(' ');
                }

                paragraph.Append(line);
                if (linePerParagraph || (pdf && ".!?".Contains(line[^1], StringComparison.Ordinal) && line.Length < longest * 0.75))
                {
                    Flush();
                }
            }

            Flush();
        }

        return blocks;
    }

    // A heading in text without marks: a numbered heading, a short line in capitals, or a short title-case line with no
    // end punctuation standing alone before a long paragraph. Returns its level.
    private static int? PlainHeading(List<string> lines, int index)
    {
        var line = lines[index].Trim();
        if (line.Length > 90 || ".,;:!?".Contains(line[^1], StringComparison.Ordinal))
        {
            return null;
        }

        if (NumberedHeadingPattern().Match(line) is { Success: true } numbered && NarrationSpeech.WordCount(line) <= 10)
        {
            return numbered.Groups["n"].Value.Count(character => character == '.') + 2;
        }

        var words = WordPattern().Matches(line).Select(match => match.Value).ToList();
        if (words.Count is 0 or > 10)
        {
            return null;
        }

        var letters = line.Where(char.IsLetter).ToList();
        if (letters.Count >= 4 && letters.All(char.IsUpper) && words.Count <= 8)
        {
            return 2;
        }

        var standsAlone = index == 0 || lines[index - 1].Trim().Length == 0;
        var next = lines.Skip(index + 1).SkipWhile(string.IsNullOrWhiteSpace).FirstOrDefault()?.Trim() ?? string.Empty;
        var capitals = words.Count(word => char.IsUpper(word[0]) || word.Length <= 3);
        return standsAlone && words.Count <= 8 && capitals == words.Count && char.IsUpper(words[0][0]) && next.Length >= 60 ? 3 : null;
    }

    // Paragraphs of 3 words or more seen 3 times or more keep only their first appearance.
    private static List<DocBlock> DropRepeats(List<DocBlock> blocks, CleanupCounts counts)
    {
        static string Key(DocBlock block) => block.Text.ToLowerInvariant();
        var seen = blocks.Where(block => block.Kind == BlockKind.Paragraph && NarrationSpeech.WordCount(block.Text) >= 3).GroupBy(Key).Where(group => group.Count() >= 3).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var kept = new List<DocBlock>(blocks.Count);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in blocks)
        {
            if (block.Kind == BlockKind.Paragraph && seen.Contains(Key(block)) && !used.Add(Key(block)))
            {
                counts.Repeats++;
                continue;
            }

            kept.Add(block);
        }

        return kept;
    }

    // Chapters from headings: split at the highest level used at least twice (after a single top title).
    private static CleanedDocument Chapters(List<DocBlock> blocks, string fallbackTitle, CleanupCounts counts, bool hasPages)
    {
        blocks = [.. blocks.Where(block => block.Level != 99)];
        var headings = blocks.Where(block => block.Kind == BlockKind.Heading).ToList();
        var title = fallbackTitle;
        if (headings.Count > 0 && headings[0] == blocks[0] && headings.Count(heading => heading.Level <= headings[0].Level) == 1)
        {
            title = headings[0].Text;
            blocks.RemoveAt(0);
            headings.RemoveAt(0);
        }

        if (headings.Count == 0)
        {
            return new CleanedDocument(title, blocks.Count == 0 ? [] : [new DocChapter(title, blocks)], counts, hasPages, false, false);
        }

        var levels = headings.GroupBy(heading => heading.Level).OrderBy(group => group.Key).ToList();
        var level = levels.FirstOrDefault(group => group.Count() >= 2)?.Key ?? levels[0].Key;
        var chapters = new List<DocChapter>();
        var current = new List<DocBlock>();
        var currentTitle = title;
        foreach (var block in blocks)
        {
            if (block.Kind == BlockKind.Heading && block.Level <= level && chapters.Count < MaxChapters - 1)
            {
                if (current.Count > 0)
                {
                    chapters.Add(new DocChapter(currentTitle, current));
                }

                current = [];
                currentTitle = block.Text;
                continue;
            }

            current.Add(block);
        }

        if (current.Count > 0 || chapters.Count == 0)
        {
            chapters.Add(new DocChapter(currentTitle, current));
        }

        return new CleanedDocument(title, chapters, counts, hasPages, false, true);
    }

    // A PowerPoint document: a chapter per slide, titled by its title placeholder (else its first line), reading its
    // speaker notes when it has any, else its text.
    private static CleanedDocument Slides(List<DocBlock> blocks, string fallbackTitle, CleanupCounts counts)
    {
        var chapters = new List<DocChapter>();
        int? slide = null;
        var text = new List<DocBlock>();
        var notes = new List<DocBlock>();
        string? title = null;
        var nextIsTitle = false;
        var inNotes = false;

        void Close()
        {
            if (slide is { } number)
            {
                var body = notes.Count > 0 ? notes : text;
                var name = title ?? text.FirstOrDefault(block => block.Text.Length <= 100)?.Text ?? $"Slide {number}";
                body = notes.Count > 0 || title is not null ? body : [.. body.Skip(1)];
                chapters.Add(new DocChapter(name, body) { Slide = number });
            }
        }

        foreach (var block in blocks)
        {
            if (block.Kind == BlockKind.Heading && SlidePattern().Match(block.Text) is { Success: true } match)
            {
                Close();
                slide = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
                (text, notes, title, nextIsTitle, inNotes) = ([], [], null, false, false);
                continue;
            }

            if (block.Level == 99)
            {
                nextIsTitle = block.Text == "\u0001title";
                inNotes |= block.Text == "\u0001notes";
                continue;
            }

            if (nextIsTitle && block.Kind is BlockKind.Paragraph or BlockKind.Heading)
            {
                title = block.Text;
                nextIsTitle = false;
                continue;
            }

            (inNotes ? notes : text).Add(block);
        }

        Close();
        return new CleanedDocument(fallbackTitle, chapters, counts, false, true, true);
    }

    // Inline clean-up: Markdown links keep their text; web addresses, footnote markers, emphasis and code marks go.
    internal static string Inline(string text, CleanupCounts counts)
    {
        text = LinkPattern().Replace(text, match =>
        {
            counts.Links += match.Groups["url"].Length > 0 ? 1 : 0;
            return match.Groups["text"].Value;
        });
        text = UrlPattern().Replace(text, _ =>
        {
            counts.Links++;
            return string.Empty;
        });
        text = FootnotePattern().Replace(text, _ =>
        {
            counts.Footnotes++;
            return string.Empty;
        });
        text = EmphasisPattern().Replace(text, string.Empty);
        text = SpacesPattern().Replace(text, " ").Trim();
        text = text.Replace(" ,", ",", StringComparison.Ordinal).Replace(" .", ".", StringComparison.Ordinal).Replace("()", string.Empty, StringComparison.Ordinal).Replace(" )", ")", StringComparison.Ordinal);
        return text.Trim();
    }

    private static List<string> Cells(string row) =>
        [.. CellSplitPattern().Split(row.Trim()[1..^1]).Select(cell => cell.Replace("\\|", "|", StringComparison.Ordinal).Trim())];

    private static string Pretty(string name)
    {
        var text = SpacesPattern().Replace(name.Replace('_', ' ').Replace('-', ' '), " ").Trim();
        return text.Length == 0 ? "Narration" : NarrationSpeech.Capitalize(text);
    }

    [GeneratedRegex(@"^\[Page (?<n>\d{1,5})(?<scan> has no text layer[^\]]*)?\]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PageMarkerPattern();

    [GeneratedRegex(@"^(?:##\s*)?Slide (?<n>\d{1,4})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SlidePattern();

    [GeneratedRegex(@"^(?<hashes>#{1,6})\s+(?<text>.+?)\s*#*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MarkdownHeadingPattern();

    [GeneratedRegex(@"^(?<n>\d{1,2}(?:\.\d{1,2}){0,3})\.?\s+\p{Lu}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberedHeadingPattern();

    [GeneratedRegex(@"^(table of )?contents$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex ContentsPattern();

    [GeneratedRegex(@"^(?:page\s+)?\d{1,4}(?:\s*(?:of|/)\s*\d{1,4})?$|^[-–—]\s*\d{1,4}\s*[-–—]$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex PageNumberPattern();

    [GeneratedRegex(@"^.{2,}?(?:\s*\.{3,}|\s*…+|\s*(?:\. ){3,})\s*\d{1,4}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LeaderPattern();

    [GeneratedRegex(@"^\[\^?\d{1,3}\]:", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FootnoteDefinitionPattern();

    [GeneratedRegex(@"^\[(?<kind>[A-Za-z]+) ""[^""]*""[^\]:]*(?::\s*(?<alt>[^\]]*))?\]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ShapeMarkerPattern();

    [GeneratedRegex(@"^!\[(?<alt>[^\]]*)\]\([^)]*\)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ImagePattern();

    [GeneratedRegex(@"^(?<name>Figure|Fig\.|Chart|Graph|Diagram|Exhibit|Illustration)\s+\d{1,3}[.:]?\s+\S", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex FigurePattern();

    [GeneratedRegex(@"^Table\s+\d{1,3}[.:]?\s+\S", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex TableCaptionPattern();

    [GeneratedRegex(@"^(?:[-*+•▪◦]|\d{1,3}[.)])\s+(?<text>.+)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ListItemPattern();

    [GeneratedRegex(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SeparatorRowPattern();

    [GeneratedRegex(@"(?<!\\)\|", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CellSplitPattern();

    [GeneratedRegex(@"!?\[(?<text>[^\]]*)\]\((?<url>[^)\s]*)\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"<?\b(?:https?://|www\.)[^\s<>()\]]+>?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"\[\^?\d{1,3}\]|[⁰¹²³⁴⁵⁶⁷⁸⁹]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FootnotePattern();

    [GeneratedRegex(@"\*\*|__|`|(?<![\p{L}\p{N}])[*_](?=\S)|(?<=\S)[*_](?![\p{L}\p{N}])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex EmphasisPattern();

    [GeneratedRegex(@"\d", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DigitsPattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SpacesPattern();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’&-]*", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex WordPattern();
}
