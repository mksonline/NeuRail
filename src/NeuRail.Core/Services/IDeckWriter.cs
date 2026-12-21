using NeuRail.Core.Data;
using NeuRail.Core.Rendering;

namespace NeuRail.Core.Services;

/// <summary>
/// Writes a <see cref="DeckPlan"/> as a PowerPoint deck (R3.4, R3.19): one slide per plan slide on the template's layout
/// of that name (or the closest one), native charts with their data embedded, native tables, pictures and speaker notes.
/// Implemented in Infrastructure with Open XML; the built-in "Clean corporate" template is used when none is given.
/// </summary>
public interface IDeckWriter
{
    /// <summary>Writes a deck.</summary>
    /// <param name="plan">What to write.</param>
    /// <param name="template">A .potx or .pptx to take the masters, layouts and theme from; null for the built-in template.</param>
    /// <param name="output">Receives the .pptx.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The theme and, per slide, the layout used and where each element was placed.</returns>
    /// <exception cref="Widgets.WidgetException">The template can't be used: not a presentation, macros, or over the package limits.</exception>
    Task<DeckWriteResult> WriteAsync(DeckPlan plan, Stream? template, Stream output, CancellationToken cancellationToken);
}

/// <summary>A deck to write, in a format-neutral form that reuses the document blocks of <see cref="DocumentPlan"/>.</summary>
/// <param name="Title">The deck's title, for its properties.</param>
/// <param name="Slides">The slides in order.</param>
public sealed record DeckPlan(string Title, IReadOnlyList<DeckSlidePlan> Slides)
{
    /// <summary>A logo shown on every slide when the template's master has no picture.</summary>
    public DeckPicture? Logo { get; init; }
}

/// <summary>One slide to write.</summary>
/// <param name="Number">Its place in the deck, from 1.</param>
/// <param name="Layout">The layout's name: one of <see cref="DeckLayouts.All"/>, or a template's own.</param>
/// <param name="Title">The headline.</param>
/// <param name="Elements">What goes on it, in reading order.</param>
/// <param name="Notes">The speaker notes as display text.</param>
public sealed record DeckSlidePlan(int Number, string Layout, string Title, IReadOnlyList<DeckPlanElement> Elements, string Notes)
{
    /// <summary>The element ids revealed one click each, in order (beats); empty for a static slide.</summary>
    public IReadOnlyList<string> Clicks { get; init; } = [];

    /// <summary>Whether a picture goes right of the bullets (IMAGE … right); left by default.</summary>
    public bool PictureRight { get; init; }
}

/// <summary>
/// An element of a slide: a <see cref="ListBlock"/> of bullets or a <see cref="ParagraphBlock"/>, a <see cref="ChartBlock"/>
/// drawn as <see cref="Chart"/>, a <see cref="TableBlock"/>, or a <see cref="Picture"/>.
/// </summary>
/// <param name="Id">The element id: <c>point1</c> (the first bullet; a list's bullets are <c>point1…</c>), <c>chart1</c>, <c>table1</c>, an image alias.</param>
public sealed record DeckPlanElement(string Id)
{
    /// <summary>The content, when it isn't a picture.</summary>
    public DocumentBlock? Block { get; init; }

    /// <summary>For a <see cref="ChartBlock"/>: how to draw it.</summary>
    public DeckChartKind Chart { get; init; } = DeckChartKind.Column;

    /// <summary>Categories (or table rows by their first cell) drawn in the accent colour.</summary>
    public IReadOnlyList<string> Highlight { get; init; } = [];

    /// <summary>A picture, cropped to fit its place without stretching.</summary>
    public DeckPicture? Picture { get; init; }
}

/// <summary>A PNG or JPEG picture.</summary>
/// <param name="MediaType"><c>image/png</c> or <c>image/jpeg</c>.</param>
/// <param name="Content">The file's bytes.</param>
public sealed record DeckPicture(string MediaType, ReadOnlyMemory<byte> Content);

/// <summary>What a deck write did.</summary>
/// <param name="Theme">The template's accent colour and font.</param>
/// <param name="Slides">Per slide: the layout used and the elements' places.</param>
public sealed record DeckWriteResult(DeckTheme Theme, IReadOnlyList<DeckSlideResult> Slides);

/// <summary>One written slide.</summary>
/// <param name="Number">The slide's number.</param>
/// <param name="Layout">The template layout used.</param>
/// <param name="Bounds">Where each element id (and <c>title</c>) was placed, as fractions of the slide.</param>
public sealed record DeckSlideResult(int Number, string Layout, IReadOnlyDictionary<string, DeckBounds> Bounds)
{
    /// <summary>Whether no layout had the asked name, so the closest was used (FCH8206).</summary>
    public bool Closest { get; init; }
}

/// <summary>The layout names of the storyboard's LAYOUT field, which the built-in template has one each of.</summary>
public static class DeckLayouts
{
    /// <summary>A title slide.</summary>
    public const string Title = "Title";

    /// <summary>The agenda.</summary>
    public const string Agenda = "Agenda";

    /// <summary>A headline and bullets.</summary>
    public const string Bullets = "Bullets";

    /// <summary>A chart filling the slide.</summary>
    public const string Chart = "Chart";

    /// <summary>A chart with bullets beside it.</summary>
    public const string ChartAndPoints = "Chart + points";

    /// <summary>Two charts side by side.</summary>
    public const string TwoCharts = "Two charts";

    /// <summary>A table.</summary>
    public const string Table = "Table";

    /// <summary>A picture filling the slide.</summary>
    public const string Image = "Image";

    /// <summary>A picture with bullets beside it.</summary>
    public const string ImageAndPoints = "Image + points";

    /// <summary>A diagram of boxes and arrows.</summary>
    public const string Diagram = "Diagram";

    /// <summary>A section divider.</summary>
    public const string Section = "Section";

    /// <summary>The closing slide.</summary>
    public const string Closing = "Closing";

    /// <summary>Every layout name, in the template's order.</summary>
    public static IReadOnlyList<string> All { get; } = [Title, Agenda, Bullets, Chart, ChartAndPoints, TwoCharts, Table, Image, ImageAndPoints, Diagram, Section, Closing];
}
