using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using Flowchemy.Core.Data;
using Flowchemy.Core.Services;
using A = DocumentFormat.OpenXml.Drawing;

namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Reads PowerPoint presentations (<c>.pptx</c>) with the Open XML SDK (MIT, R1.56): each slide in order with its
/// shapes' text, each shape's name, kind and geometry (position and size in centimetres, from the slide or, for a
/// placeholder, from its layout), tables as Markdown tables, pictures with their alternative text, and the speaker notes.
/// </summary>
public sealed class PresentationDocumentParser : IDocumentParser
{
    private const double EmuPerCentimetre = 360_000;

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".pptx"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        var text = await OfficePackage.ReadAsync(
            content, fileName, "PowerPoint", stream => PresentationDocument.Open(stream, false, OfficePackage.Settings), Read, cancellationToken).ConfigureAwait(false);
        return new Document(fileName, text);
    }

    private static string Read(PresentationDocument presentation, CancellationToken cancellationToken)
    {
        var text = new DocumentText(ParserLimits.MaxCharacters);
        var part = presentation.PresentationPart;
        var number = 0;
        foreach (var slideId in part?.Presentation?.SlideIdList?.Elements<SlideId>() ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (text.IsFull || slideId.RelationshipId?.Value is not { } id || part!.GetPartById(id) is not SlidePart slidePart)
            {
                continue;
            }

            number++;
            var hidden = slidePart.Slide?.Show?.Value == false ? " (hidden)" : string.Empty;
            text.Paragraph().AppendLine($"## Slide {number}{hidden}").Paragraph();
            WriteShapes(text, slidePart.Slide?.CommonSlideData?.ShapeTree, slidePart.SlideLayoutPart);
            if (Notes(slidePart) is { Length: > 0 } notes)
            {
                text.Paragraph().AppendLine("Speaker notes:").AppendLine(notes);
            }
        }

        return text.ToString();
    }

    private static void WriteShapes(DocumentText text, OpenXmlCompositeElement? tree, SlideLayoutPart? layout)
    {
        foreach (var element in tree?.ChildElements ?? [])
        {
            if (text.IsFull)
            {
                return;
            }

            switch (element)
            {
                case Shape shape:
                    WriteShape(text, shape, layout);
                    break;
                case GroupShape group:
                    WriteShapes(text, group, layout);
                    break;
                case Picture picture:
                    var properties = picture.NonVisualPictureProperties?.NonVisualDrawingProperties;
                    var description = properties?.Description?.Value is { Length: > 0 } alt ? $": {alt}" : string.Empty;
                    text.AppendLine($"[Picture \"{properties?.Name?.Value}\"{Geometry(picture.ShapeProperties?.Transform2D)}{description}]");
                    break;
                case GraphicFrame frame when frame.Descendants<A.Table>().FirstOrDefault() is { } table:
                    text.AppendLine($"[Table \"{frame.NonVisualGraphicFrameProperties?.NonVisualDrawingProperties?.Name?.Value}\"{Geometry(frame.Transform)}]");
                    MarkdownTable.Write(text, [.. table.Elements<A.TableRow>().Select(row => (IReadOnlyList<string>)[.. row.Elements<A.TableCell>().Select(cell => cell.InnerText)])]);
                    break;
            }
        }
    }

    private static void WriteShape(DocumentText text, Shape shape, SlideLayoutPart? layout)
    {
        var drawing = shape.NonVisualShapeProperties?.NonVisualDrawingProperties;
        var placeholder = shape.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape;
        var kind = placeholder is null ? "shape" : placeholder.Type?.Value is { } type ? ((IEnumValue)type).Value : "body";
        var transform = shape.ShapeProperties?.Transform2D ?? LayoutTransform(layout, placeholder);
        text.AppendLine($"[{kind} \"{drawing?.Name?.Value}\"{Geometry(transform)}]");
        foreach (var paragraph in shape.TextBody?.Elements<A.Paragraph>() ?? [])
        {
            var line = string.Concat(paragraph.Descendants<A.Text>().Select(run => run.Text)).Trim();
            if (line.Length > 0)
            {
                text.AppendLine(line);
            }
        }
    }

    // A placeholder without its own position inherits the matching placeholder's from the slide layout.
    private static OpenXmlElement? LayoutTransform(SlideLayoutPart? layout, PlaceholderShape? placeholder)
    {
        if (layout?.SlideLayout?.CommonSlideData?.ShapeTree is not { } tree || placeholder is null)
        {
            return null;
        }

        return tree.Descendants<Shape>().FirstOrDefault(candidate =>
            candidate.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape is { } match
            && ((placeholder.Index?.Value is { } index && match.Index?.Value == index)
                || (placeholder.Index is null && match.Type?.Value == placeholder.Type?.Value)))?.ShapeProperties?.Transform2D;
    }

    private static string Geometry(OpenXmlElement? transform)
    {
        var offset = transform?.GetFirstChild<A.Offset>();
        var extents = transform?.GetFirstChild<A.Extents>();
        if (offset?.X?.Value is not { } x || offset.Y?.Value is not { } y || extents?.Cx?.Value is not { } width || extents.Cy?.Value is not { } height)
        {
            return string.Empty;
        }

        return string.Create(CultureInfo.InvariantCulture, $" at {x / EmuPerCentimetre:0.0}, {y / EmuPerCentimetre:0.0} cm, {width / EmuPerCentimetre:0.0} × {height / EmuPerCentimetre:0.0} cm");
    }

    private static string Notes(SlidePart slide)
    {
        var shapes = slide.NotesSlidePart?.NotesSlide?.CommonSlideData?.ShapeTree?.Descendants<Shape>() ?? [];
        var body = shapes.Where(shape =>
            shape.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape?.Type?.Value is not { } type || type == PlaceholderValues.Body);
        return string.Join("\n", body.SelectMany(shape => shape.TextBody?.Elements<A.Paragraph>() ?? [])
            .Select(paragraph => string.Concat(paragraph.Descendants<A.Text>().Select(run => run.Text)).Trim())
            .Where(line => line.Length > 0));
    }
}
