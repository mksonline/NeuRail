using Flowchemy.Core.Data;
using Flowchemy.Core.Services;
using Flowchemy.Core.Widgets;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Reads the text layer of PDF files with PdfPig (Apache-2.0, R1.56), page by page in reading order. A page with images
/// but no text is a scanned page: its place in the text says that it needs OCR (R1.54), which Flowchemy doesn't do yet,
/// so a scanned file still loads and says why it has no text.
/// </summary>
public sealed class PdfDocumentParser : IDocumentParser
{
    /// <summary>The note a scanned page leaves in the text; the Environment page shows whether an OCR tool is installed.</summary>
    public const string OcrNote = "has no text layer: it is a scanned image, and reading it needs OCR (see the Environment page)";

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".pdf"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        try
        {
            using var pdf = PdfDocument.Open(buffer.ToArray(), new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            return new Document(fileName, Read(pdf, cancellationToken));
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new WidgetException($"\"{fileName}\" is protected by a password.", "Save a copy without the password, and load that.", exception);
        }
        // A malformed file can make a third-party parser throw almost anything; only cancellation and our own messages pass.
        catch (Exception exception) when (exception is not (OperationCanceledException or WidgetException or OutOfMemoryException))
        {
            throw new WidgetException($"\"{fileName}\" isn't a PDF file Flowchemy can read.", "Open it in a PDF reader, print or save it again as PDF, and load it again.", exception);
        }
    }

    private static string Read(PdfDocument pdf, CancellationToken cancellationToken)
    {
        var text = new DocumentText(ParserLimits.MaxCharacters);
        var multiple = pdf.NumberOfPages > 1;
        foreach (var page in pdf.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pageText = ContentOrderTextExtractor.GetText(page).ReplaceLineEndings("\n").Trim();
            text.Paragraph();
            if (pageText.Length == 0)
            {
                if (IsScanned(page))
                {
                    text.AppendLine($"[Page {page.Number} {OcrNote}.]");
                }

                continue;
            }

            if (multiple)
            {
                text.AppendLine($"[Page {page.Number}]");
            }

            text.AppendLine(pageText);
            if (text.IsFull)
            {
                break;
            }
        }

        return text.ToString();
    }

    private static bool IsScanned(Page page) => page.GetImages().Any();
}
