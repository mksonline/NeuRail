using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using A = DocumentFormat.OpenXml.Drawing;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads a Word storyboard (DEC-085): one line per paragraph, list items as <c>- </c> bullets (indented below the first
/// level), headings, bold and tables' borders ignored, and pasted PNG or JPEG pictures with their caption (alternative text,
/// or a following Caption paragraph) as their short name. The package limits of <see cref="OfficePackage"/> apply.
/// </summary>
public sealed class StoryboardDocxReader : IStoryboardFileReader
{
    /// <summary>The most pictures one storyboard holds.</summary>
    public const int MaxPictures = 50;

    /// <summary>The largest picture, in bytes.</summary>
    public const int MaxPictureBytes = 20 * 1024 * 1024;

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".docx"];

    /// <inheritdoc />
    public Task<StoryboardFile> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken) =>
        OfficePackage.ReadAsync(content, fileName, "Word", stream => WordprocessingDocument.Open(stream, false, OfficePackage.Settings), Read, cancellationToken);

    private static StoryboardFile Read(WordprocessingDocument word, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var pictures = new List<StoryboardPicture>();
        var characters = 0L;
        var copies = new Dictionary<ImagePart, byte[]?>();
        if (word.MainDocumentPart is { Document.Body: { } body } main)
        {
            var paragraphs = body.Descendants<W.Paragraph>().ToList();
            for (var i = 0; i < paragraphs.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var paragraph = paragraphs[i];
                if (Style(paragraph).Equals("Caption", StringComparison.OrdinalIgnoreCase) && i > 0 && paragraphs[i - 1].Descendants<W.Drawing>().Any())
                {
                    continue;
                }

                var text = Text(paragraph);
                var prefix = paragraph.ParagraphProperties?.NumberingProperties is { } numbering
                    ? (numbering.NumberingLevelReference?.Val?.Value is > 0 ? "  - " : "- ")
                    : string.Empty;
                foreach (var line in text.Split('\n'))
                {
                    if (line.Trim().Length > 0)
                    {
                        lines.Add(prefix + line.TrimEnd());
                        characters += lines[^1].Length;
                        prefix = prefix.Length > 0 ? "  " : prefix;
                    }
                }

                foreach (var drawing in paragraph.Descendants<W.Drawing>())
                {
                    if (pictures.Count < MaxPictures && Picture(main, copies, drawing, i + 1 < paragraphs.Count ? paragraphs[i + 1] : null, Math.Max(1, lines.Count)) is { } picture)
                    {
                        pictures.Add(picture);
                    }
                }

                if (characters > ParserLimits.MaxCharacters)
                {
                    throw new WidgetException("The Word storyboard has more text than NeuRail reads.", "Split it into two storyboards.");
                }
            }
        }

        return new StoryboardFile(string.Join('\n', lines), pictures);
    }

    // A picture used twice is read once: its bytes are shared, so 50 uses of one small image never make 50 copies.
    private static StoryboardPicture? Picture(MainDocumentPart main, Dictionary<ImagePart, byte[]?> copies, W.Drawing drawing, W.Paragraph? next, int line)
    {
        if (drawing.Descendants<A.Blip>().FirstOrDefault()?.Embed?.Value is not { } id || main.GetPartById(id) is not ImagePart image)
        {
            return null;
        }

        var type = image.ContentType;
        if (type is not ("image/png" or "image/jpeg"))
        {
            return null;
        }

        if (!copies.TryGetValue(image, out var content))
        {
            content = copies[image] = Copy(image);
        }

        if (content is null)
        {
            return null;
        }

        var properties = drawing.Descendants<WP.DocProperties>().FirstOrDefault();
        var caption = new[] { properties?.Title?.Value, properties?.Description?.Value, next is not null && Style(next).Equals("Caption", StringComparison.OrdinalIgnoreCase) ? Text(next) : null }
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text))?.Trim() ?? string.Empty;
        return new StoryboardPicture(caption.Length > 40 ? caption[..40] : caption, type, content, line);
    }

    // Copies at most one buffer past the limit: a larger picture is skipped (null), never held whole.
    private static byte[]? Copy(ImagePart image)
    {
        using var stream = image.GetStream();
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length > MaxPictureBytes)
            {
                return null;
            }
        }

        return copy.ToArray();
    }

    // Hidden text (Word's "Hidden" font effect) isn't read: a co-editor can't slip a SOURCES or DATA line in unseen.
    private static bool Hidden(W.Text text) =>
        text.Parent is W.Run { RunProperties.Vanish: { } vanish } && (vanish.Val is null || vanish.Val.Value);

    private static string Style(W.Paragraph paragraph) => paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? string.Empty;

    private static string Text(OpenXmlElement paragraph)
    {
        var line = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            switch (element)
            {
                case W.Text run when !Hidden(run):
                    line.Append(run.Text);
                    break;
                case W.TabChar:
                    line.Append(' ');
                    break;
                case W.Break or W.CarriageReturn:
                    line.Append('\n');
                    break;
            }
        }

        return line.ToString();
    }
}
