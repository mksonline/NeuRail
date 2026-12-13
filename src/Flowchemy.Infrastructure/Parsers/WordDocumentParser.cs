using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Flowchemy.Core.Data;
using Flowchemy.Core.Services;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Reads Word documents (<c>.docx</c>) with the Open XML SDK (MIT, R1.56): paragraphs in order, headings as Markdown
/// headings (<c>#</c> per level), list items as <c>-</c>, and tables as Markdown tables.
/// </summary>
public sealed class WordDocumentParser : IDocumentParser
{
    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".docx"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        var text = await OfficePackage.ReadAsync(
            content, fileName, "Word", stream => WordprocessingDocument.Open(stream, false, OfficePackage.Settings), Read, cancellationToken).ConfigureAwait(false);
        return new Document(fileName, text);
    }

    private static string Read(WordprocessingDocument word, CancellationToken cancellationToken)
    {
        var text = new DocumentText(ParserLimits.MaxCharacters);
        if (word.MainDocumentPart?.Document?.Body is { } body)
        {
            WriteBlocks(text, body.ChildElements, cancellationToken);
        }

        return text.ToString();
    }

    private static void WriteBlocks(DocumentText text, IEnumerable<OpenXmlElement> blocks, CancellationToken cancellationToken)
    {
        foreach (var block in blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (text.IsFull)
            {
                return;
            }

            switch (block)
            {
                case W.Paragraph paragraph:
                    WriteParagraph(text, paragraph);
                    break;
                case W.Table table:
                    text.Paragraph();
                    MarkdownTable.Write(text, [.. table.Elements<W.TableRow>().Select(row => (IReadOnlyList<string>)[.. row.Elements<W.TableCell>().Select(CellText)])]);
                    text.Paragraph();
                    break;
                case W.SdtBlock content when content.SdtContentBlock is { } inner:
                    WriteBlocks(text, inner.ChildElements, cancellationToken);
                    break;
            }
        }
    }

    private static void WriteParagraph(DocumentText text, W.Paragraph paragraph)
    {
        var line = ParagraphText(paragraph).Trim();
        if (line.Length == 0)
        {
            return;
        }

        var style = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? string.Empty;
        var prefix = style.Equals("Title", StringComparison.OrdinalIgnoreCase) ? "# "
            : style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) && int.TryParse(style.AsSpan(7), out var level) && level is >= 1 and <= 6
                ? new string('#', Math.Min(level + 1, 6)) + " "
            : paragraph.ParagraphProperties?.NumberingProperties is not null ? "- "
            : string.Empty;
        if (prefix.StartsWith('#'))
        {
            text.Paragraph().AppendLine(prefix + line).Paragraph();
        }
        else
        {
            text.AppendLine(prefix + line);
        }
    }

    private static string CellText(W.TableCell cell) =>
        string.Join(" ", cell.Elements<W.Paragraph>().Select(ParagraphText).Where(line => line.Length > 0));

    private static string ParagraphText(W.Paragraph paragraph)
    {
        var line = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            switch (element)
            {
                case W.Text run:
                    line.Append(run.Text);
                    break;
                case W.TabChar:
                    line.Append('\t');
                    break;
                case W.Break or W.CarriageReturn:
                    line.Append('\n');
                    break;
            }
        }

        return line.ToString();
    }
}
