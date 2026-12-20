using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>A rectangle in EMU.</summary>
internal readonly record struct Box(long X, long Y, long W, long H)
{
    public long Right => X + W;

    public long Bottom => Y + H;

    /// <summary>The box as fractions of a slide (§12 G15).</summary>
    public DeckBounds Fraction(long width, long height) =>
        new(Math.Round((double)X / width, 4), Math.Round((double)Y / height, 4), Math.Round((double)W / width, 4), Math.Round((double)H / height, 4));
}

/// <summary>
/// Where things go on a slide: the built-in template's title and body boxes, and how a layout splits its body between a
/// chart, a table, a picture and bullets. A user template's own title and body placeholders replace the built-in boxes.
/// </summary>
internal static class DeckGeometry
{
    public const long Margin = 548640;
    public const long Gap = 274320;

    public static Box TitleBox { get; } = new(Margin, 320040, BuiltInTemplate.Width - (2 * Margin), 868680);

    public static Box BodyBox { get; } = new(Margin, 1463040, BuiltInTemplate.Width - (2 * Margin), 4846320);

    public static Box CentreTitle { get; } = new(Margin * 2, 2011680, BuiltInTemplate.Width - (4 * Margin), 1371600);

    public static Box CentreSubtitle { get; } = new(Margin * 2, 3566160, BuiltInTemplate.Width - (4 * Margin), 1554480);

    /// <summary>The logo's box: bottom right, one inch wide.</summary>
    public static Box Logo(long width, long height) => new(width - Margin - 914400, height - 594360, 914400, 411480);

    /// <summary>
    /// The boxes of a slide's elements, by id: the chart or table and the picture take the main part of the body, bullets
    /// the rest (beside them, or all of it when alone). Two charts share the body.
    /// </summary>
    public static Dictionary<string, Box> Place(string layout, Box body, IReadOnlyList<DeckPlanElement> elements, bool pictureRight)
    {
        var boxes = new Dictionary<string, Box>(StringComparer.Ordinal);
        var visuals = elements.Where(element => element.Picture is not null || element.Block is Core.Rendering.ChartBlock or Core.Rendering.TableBlock).ToList();
        var text = elements.Where(element => !visuals.Contains(element)).ToList();
        if (visuals.Count == 0)
        {
            foreach (var element in text)
            {
                boxes[element.Id] = body;
            }

            return boxes;
        }

        var share = text.Count == 0 ? 1.0 : layout is DeckLayouts.ImageAndPoints ? 0.45 : 0.62;
        var visualWidth = (long)((body.W - (text.Count == 0 ? 0 : Gap)) * share);
        var textWidth = body.W - visualWidth - Gap;
        var visualX = pictureRight && text.Count > 0 ? body.Right - visualWidth : body.X;
        var textX = pictureRight ? body.X : visualX + visualWidth + Gap;
        var each = (visualWidth - (Gap * (visuals.Count - 1))) / visuals.Count;
        for (var i = 0; i < visuals.Count; i++)
        {
            boxes[visuals[i].Id] = new Box(visualX + (i * (each + Gap)), body.Y, each, body.H);
        }

        foreach (var element in text)
        {
            boxes[element.Id] = new Box(textX, body.Y, textWidth, body.H);
        }

        return boxes;
    }

    /// <summary>A picture's crop (per mille of each side) so it fills the box without stretching.</summary>
    public static (int Left, int Top, int Right, int Bottom) Crop(int pixelWidth, int pixelHeight, Box box)
    {
        var picture = (double)pixelWidth / pixelHeight;
        var place = (double)box.W / box.H;
        if (Math.Abs(picture - place) < 0.001)
        {
            return (0, 0, 0, 0);
        }

        if (picture > place)
        {
            var cut = (int)Math.Round((1 - (place / picture)) / 2 * 100000);
            return (cut, 0, cut, 0);
        }

        var cutHeight = (int)Math.Round((1 - (picture / place)) / 2 * 100000);
        return (0, cutHeight, 0, cutHeight);
    }
}
