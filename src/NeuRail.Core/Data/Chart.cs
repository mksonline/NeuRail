namespace NeuRail.Core.Data;

/// <summary>The kind of a <see cref="ChartSpec"/> (R2.13, Q6).</summary>
public enum ChartKind
{
    /// <summary>Picked from the data: a line over dates, bars over text, a scatter of two number columns. A spec never keeps it.</summary>
    Auto,

    /// <summary>Lines over the labels, one per series.</summary>
    Line,

    /// <summary>Bars side by side for each label, one per series.</summary>
    Bar,

    /// <summary>Bars stacked for each label, one segment per series.</summary>
    Stacked,

    /// <summary>Points at (<see cref="ChartSpec.X"/>, value), one colour per series.</summary>
    Scatter,

    /// <summary>One slice per label, of the first series.</summary>
    Pie,
}

/// <summary>One series of a chart: a value per label, or empty where the table had none.</summary>
/// <param name="Name">The series' name, the column it came from.</param>
/// <param name="Values">A value per label of the spec, in order; <see langword="null"/> where the cell was empty.</param>
public sealed record ChartSeries(string Name, IReadOnlyList<decimal?> Values);

/// <summary>
/// What a chart shows, as data (Q6): the kind, the title, the labels along the x axis and the series. It is the
/// <c>chart</c> data type's JSON form, so another tool can draw the same chart; <see cref="Chart.Svg"/> is NeuRail's drawing of it.
/// </summary>
/// <param name="Kind">The kind; never <see cref="ChartKind.Auto"/> once made.</param>
/// <param name="Title">The title; may be empty.</param>
/// <param name="XLabel">The x axis' name, the column the labels came from.</param>
/// <param name="YLabel">The y axis' name; for one series, its name.</param>
/// <param name="Labels">The labels along the x axis (or the pie's slices), as the table's text form writes them.</param>
/// <param name="Series">The series, each with one value per label.</param>
public sealed record ChartSpec(ChartKind Kind, string Title, string XLabel, string YLabel, IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series)
{
    /// <summary>The most labels (points per series) a chart has.</summary>
    public const int MaxLabels = 500;

    /// <summary>The most series a chart has: one per colour of its fixed palette, never a generated colour.</summary>
    public const int MaxSeries = 8;

    /// <summary>For <see cref="ChartKind.Scatter"/>: the x value of each label; <see langword="null"/> for other kinds.</summary>
    public IReadOnlyList<decimal?>? X { get; init; }
}

/// <summary>A chart: its spec and NeuRail's SVG drawing of it, the value of the <c>chart</c> data type (R2.13).</summary>
/// <param name="Spec">What the chart shows.</param>
/// <param name="Svg">
/// The drawing, an SVG document built from escaped text only, with no script, link or external reference. Show it as an
/// image (an <c>&lt;img&gt;</c> with a data URI), never inline in a page, so even a faulty drawing can't run anything.
/// </param>
public sealed record Chart(ChartSpec Spec, string Svg);
