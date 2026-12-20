using System.Text.RegularExpressions;
using NeuRail.Widgets.Media.Shared;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>One planned slide: what the writer gets and what the manifest says about it.</summary>
internal sealed record PlannedSlide(DeckSlidePlan Plan, DeckSlide Manifest, IReadOnlyDictionary<string, object> Data);

/// <summary>
/// Turns the storyboard, each slide's table and pictures into a <see cref="DeckPlan"/> and the manifest's slides (spec
/// "Building charts and tables", "Layout and text"): the key message as the action title, bullets within limits, the
/// chart the CHART text or the data's shape asks for, pivots as tables with an appendix slide when cut, and notes.
/// </summary>
internal sealed partial class DeckPlanner(StoryboardDocument storyboard, DeckFindings findings, NotesWriter notes)
{
    public async Task<List<PlannedSlide>> PlanAsync(
        IReadOnlyDictionary<int, SlideTable> tables, IReadOnlyDictionary<string, DeckPicture> pictures, CancellationToken cancellationToken)
    {
        var planned = new List<PlannedSlide>();
        var appendix = new List<(StoryboardSlide Slide, PivotTable Pivot)>();
        foreach (var slide in storyboard.Slides)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = tables.GetValueOrDefault(slide.Number);
            var chart = data is null ? null : Chart(slide, data);
            var layout = LayoutOf(slide, data, chart);
            var titleLayout = layout is DeckLayouts.Title or DeckLayouts.Section or DeckLayouts.Closing;
            var (headline, cutHeadline) = SlideTextFitter.Headline(slide.KeyMessage is { Length: > 0 } key && !(titleLayout && slide.Number == 1 && key == storyboard.Title) ? key : slide.Number == 1 && storyboard.Title is { } deckTitle ? deckTitle : slide.Title);
            var bulletsIn = slide.Content.Select(line => line.Text).ToList();
            if (bulletsIn.Count == 0 && layout == DeckLayouts.Agenda)
            {
                bulletsIn = [.. storyboard.Slides.Where(other => other.Number != slide.Number && other.Layout is not (DeckLayouts.Title or DeckLayouts.Agenda or DeckLayouts.Closing)).Select(other => other.Title)];
                findings.Info(slide.Number, IssueCodes.NotesGenerated, $"Slide {slide.Number}: the agenda lists the other slides' titles, because it has no CONTENT.", "Add CONTENT to the agenda slide to word it yourself.");
            }

            var (bullets, cut) = SlideTextFitter.Bullets(bulletsIn);
            var shortened = new List<string>();
            if (cutHeadline is not null)
            {
                shortened.Add(cutHeadline);
            }

            shortened.AddRange(cut);
            foreach (var original in shortened)
            {
                findings.Warning(slide.Number, IssueCodes.TextShortened, $"Slide {slide.Number}: shortened \"{Short(original)}\" to fit the slide.", "Shorten it in the storyboard: a headline has at most 12 words, and a slide at most 5 bullets of 12 words.");
            }

            var elements = new List<DeckPlanElement>();
            var manifestElements = new List<DeckElement> { new("title", "text") { Text = headline } };
            var slideData = new Dictionary<string, object>(StringComparer.Ordinal);
            if (chart is not null)
            {
                var highlight = Highlight(slide, chart.Spec.Labels);
                if (chart.Pivot is { } pivot)
                {
                    elements.Add(new DeckPlanElement("table1") { Block = new TableBlock(string.Empty, pivot.Header, pivot.Rows), Chart = DeckChartKind.PivotTable, Highlight = highlight });
                    manifestElements.Add(new DeckElement("table1", "table") { ChartType = "pivotTable", Data = DataName(slide.Number, "table1"), Categories = [.. pivot.Rows.Select(row => row[0])], Highlight = Nullable(highlight) });
                    slideData["table1"] = new TableBlock(string.Empty, pivot.FullHeader, pivot.Full);
                    if (pivot.Cut)
                    {
                        appendix.Add((slide, pivot));
                        findings.Warning(slide.Number, IssueCodes.PivotCut, $"Slide {slide.Number}: the pivot has {pivot.Full.Count - 1} rows and {pivot.Full[0].Count - 2} columns, more than {ChartChooser.PivotRows} × {ChartChooser.PivotColumns}; the slide shows the largest, and the full table is on an appendix slide.", "Filter the data, or ask for fewer rows in CHART.");
                    }
                }
                else
                {
                    elements.Add(new DeckPlanElement("chart1") { Block = new ChartBlock(chart.Spec), Chart = chart.Kind, Highlight = highlight });
                    manifestElements.Add(new DeckElement("chart1", "chart") { ChartType = Camel(chart.Kind), Data = DataName(slide.Number, "chart1"), Categories = chart.Spec.Labels, Highlight = Nullable(highlight) });
                    slideData["chart1"] = chart.Spec;
                }
            }
            else if (data is not null)
            {
                var block = TableBlock.From(data.Table);
                elements.Add(new DeckPlanElement("table1") { Block = block });
                manifestElements.Add(new DeckElement("table1", "table") { Data = DataName(slide.Number, "table1") });
                slideData["table1"] = block;
            }

            foreach (var image in slide.Images)
            {
                if (pictures.TryGetValue(image.Alias, out var picture))
                {
                    elements.Add(new DeckPlanElement(image.Alias) { Picture = picture });
                    manifestElements.Add(new DeckElement(image.Alias, "image") { File = AssetName(image.Alias) });
                }
            }

            if (bullets.Count > 0)
            {
                elements.Add(new DeckPlanElement("point1") { Block = new ListBlock(false, [.. bullets.Select(bullet => (IReadOnlyList<TextRun>)[new TextRun(bullet)])]) });
                manifestElements.AddRange(bullets.Select((bullet, i) => new DeckElement($"point{i + 1}", "bullet") { Text = bullet }));
            }

            var slideNotes = await notes.WriteAsync(slide, headline, bullets, chart, data, cancellationToken);
            var clicks = Clicks(slide, slideNotes, elements, bullets.Count, chart);
            var plan = new DeckSlidePlan(slide.Number, layout, headline, elements, slideNotes.Display) { Clicks = clicks, PictureRight = slide.Images.Any(image => image.Position == ImagePosition.Right) };
            var manifest = new DeckSlide(slide.Number, headline, layout, manifestElements, slideNotes)
            {
                KeyMessage = slide.KeyMessage,
                Video = slide.Video is { } video ? new DeckVideo { Show = video.Show, Highlight = video.Highlight, Special = video.Special is { Length: > 0 } special ? [special] : [] } : null,
                Sources = [.. slide.Data.Select(line => line.ToString())],
                Shortened = shortened,
            };
            planned.Add(new PlannedSlide(plan, manifest, slideData));
        }

        var number = planned.Count;
        foreach (var (slide, pivot) in appendix)
        {
            number++;
            var title = $"Appendix: {slide.Title}";
            var element = new DeckPlanElement("table1") { Block = new TableBlock(string.Empty, pivot.FullHeader, pivot.Full), Chart = DeckChartKind.PivotTable };
            var empty = new DeckNotes([], Authored: false);
            planned.Add(new PlannedSlide(
                new DeckSlidePlan(number, DeckLayouts.Table, title, [element], string.Empty),
                new DeckSlide(number, title, DeckLayouts.Table, [new("title", "text") { Text = title }, new("table1", "table") { ChartType = "pivotTable", Data = DataName(number, "table1") }], empty) { StoryboardSlide = slide.Number },
                new Dictionary<string, object> { ["table1"] = element.Block! }));
        }

        return planned;
    }

    /// <summary>The package name of an element's rows, such as <c>s03-chart1</c> (<see cref="DeckPackage.PieceSubject"/>).</summary>
    public static string DataName(int slide, string element) => $"s{slide:00}-{element}";

    /// <summary>The package name of a picture, such as <c>warehouse</c> (<see cref="DeckPackage.PieceSubject"/>).</summary>
    public static string AssetName(string alias) => ArtifactNames.Slug(alias, 20, "image");

    // Each beat's ON as a click on one of the slide's shapes (FCH8201 when the slide has no such part). A box or arrow of a
    // Redraw diagram reveals the picture until diagrams are rebuilt (FCH8208); a chart's category reveals the whole chart.
    private List<string> Clicks(StoryboardSlide slide, DeckNotes notes, List<DeckPlanElement> elements, int bullets, SlideChart? chart)
    {
        var clicks = new List<string>();
        foreach (var on in notes.Beats.Select(beat => beat.On).OfType<string>())
        {
            if (Target(slide, on, elements, bullets, chart) is { } target)
            {
                clicks.Add(target);
            }
            else
            {
                findings.Error(
                    slide.Number,
                    IssueCodes.ElementMissing,
                    $"Slide {slide.Number}: a beat's ON names \"{Describe(on)}\", which the slide doesn't have.",
                    "Use title, chart, chart › a category of the chart, point N up to the number of bullets, an image's short name, or box › label on a Redraw diagram.");
            }
        }

        return clicks;
    }

    // An ON target as the storyboard writes it: point4 → point 4, chart1>Q9 → chart › Q9.
    private static string Describe(string on) =>
        ShortId().Replace(on, match => match.Groups[1].Success ? match.Groups[1].Value : "point ").Replace(">", " › ", StringComparison.Ordinal);

    [GeneratedRegex(@"^(?:(chart|table)1(?=$|>)|point(?=\d+$))", RegexOptions.CultureInvariant)]
    private static partial Regex ShortId();

    private static string? Target(StoryboardSlide slide, string on, List<DeckPlanElement> elements, int bullets, SlideChart? chart)
    {
        if (on == "title")
        {
            return on;
        }

        if (on.StartsWith("point", StringComparison.Ordinal) && int.TryParse(on.AsSpan(5), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var point))
        {
            return point >= 1 && point <= bullets ? on : null;
        }

        var parts = on.Split('>');
        if (parts[0] is "box" or "arrow")
        {
            return slide.Images.FirstOrDefault(image => image.Treatment == ImageTreatment.Redraw && elements.Any(element => element.Id == image.Alias))?.Alias;
        }

        // A chart shown as a pivot table answers to ON chart too.
        var id = parts[0].StartsWith("chart", StringComparison.Ordinal) && chart?.Pivot is not null ? "table1" : parts[0];
        var element = elements.FirstOrDefault(known => string.Equals(known.Id, id, StringComparison.OrdinalIgnoreCase));
        if (element is null || parts.Length == 1)
        {
            return element?.Id;
        }

        var categories = chart?.Pivot is { } pivot ? pivot.Rows.Select(row => row[0]) : chart?.Spec.Labels ?? [];
        return categories.Contains(parts[1].Trim(), StringComparer.OrdinalIgnoreCase) ? element.Id + ">" + parts[1].Trim() : null;
    }

    private SlideChart? Chart(StoryboardSlide slide, SlideTable data)
    {
        var chart = ChartChooser.Choose(slide.Chart, data);
        if (chart is { Chosen: true })
        {
            var inference = new Inference(SlideData.Subject(slide.Number, "chart"), "chart-choice", $"Which chart shows slide {slide.Number}'s data?", Camel(chart.Kind), "rule:chart-shape@1")
            {
                Confidence = 0.7,
                Evidence = [new InferenceEvidence("data", chart.Reason)],
                Anchor = ArtifactHash.OfText(string.Join("\n", data.Table.Columns.Select(column => column.Name + ":" + column.Type)) + "\n" + slide.Chart),
            };
            findings.Decide(inference);
        }

        return chart;
    }

    private static string LayoutOf(StoryboardSlide slide, SlideTable? data, SlideChart? chart)
    {
        if (slide.Layout is { Length: > 0 } layout)
        {
            return DeckLayouts.All.FirstOrDefault(known => string.Equals(Normalize(known), Normalize(layout), StringComparison.Ordinal)) ?? layout.Trim();
        }

        return slide.Number == 1 ? DeckLayouts.Title
            : chart?.Pivot is not null || data is not null && chart is null ? DeckLayouts.Table
            : chart is not null ? (slide.Content.Count > 0 ? DeckLayouts.ChartAndPoints : DeckLayouts.Chart)
            : slide.Images.Count > 0 ? (slide.Content.Count > 0 ? DeckLayouts.ImageAndPoints : DeckLayouts.Image)
            : DeckLayouts.Bullets;
    }

    private static string Normalize(string text) => string.Join(' ', text.ToLowerInvariant().Replace("&", "+", StringComparison.Ordinal).Replace(" and ", " + ", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // Categories the key message or a beat names (Q3 in "Q3 beat target by 12%", chart › Q3).
    private static List<string> Highlight(StoryboardSlide slide, IReadOnlyList<string> labels)
    {
        var named = new List<string>();
        var text = slide.KeyMessage ?? string.Empty;
        foreach (var label in labels.Where(label => label.Length > 0))
        {
            if (Regex.IsMatch(text, $@"(?<![\w]){Regex.Escape(label)}(?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            {
                named.Add(label);
            }
        }

        foreach (var beat in slide.Notes?.Beats ?? [])
        {
            if (beat.On?.Part is { } part && labels.FirstOrDefault(label => string.Equals(label, part.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found && !named.Contains(found))
            {
                named.Add(found);
            }
        }

        return named;
    }

    private static IReadOnlyList<string>? Nullable(List<string> list) => list.Count == 0 ? null : list;

    private static string Camel(DeckChartKind kind) => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    private static string Short(string text) => text.Length > 120 ? text[..120] + "…" : text;
}
