using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Core.Rendering;

/// <summary>
/// What a document says, as blocks in order (R3.19, DEC-094): the one model Document Writer renders to Word, PDF and
/// Markdown, and that the presentation writer reuses for slides. It holds text already masked and checked: writers draw
/// it as it is and never fetch anything.
/// </summary>
/// <param name="Title">The document's title; may be empty.</param>
/// <param name="Blocks">The blocks, in reading order.</param>
public sealed record DocumentPlan(string Title, IReadOnlyList<DocumentBlock> Blocks)
{
    /// <summary>The most blocks a plan holds.</summary>
    public const int MaxBlocks = 10_000;

    /// <summary>The plan as JSON, in a stable shape: its canonical hash keys what is rendered from it.</summary>
    /// <returns>The JSON object.</returns>
    public JsonObject ToJson() => new()
    {
        ["title"] = Title,
        ["blocks"] = new JsonArray([.. Blocks.Select(block => (JsonNode)block.ToJson())]),
    };

    /// <summary>The canonical hash of <see cref="ToJson"/>: the same plan gives the same hash on every machine.</summary>
    /// <returns>A SHA-256 hex hash.</returns>
    public string Hash() => CanonicalJson.Hash(ToJson());
}

/// <summary>A piece of text with its emphasis, and a link when it is one.</summary>
/// <param name="Text">The text; a code run may hold line breaks.</param>
public sealed record TextRun(string Text)
{
    /// <summary>Whether it is bold.</summary>
    public bool Bold { get; init; }

    /// <summary>Whether it is italic.</summary>
    public bool Italic { get; init; }

    /// <summary>Whether it is code, drawn in a fixed-width face.</summary>
    public bool Code { get; init; }

    /// <summary>The address it links to: only http, https and mailto (<see cref="DocumentLinks.IsAllowed"/>); otherwise <see langword="null"/>.</summary>
    public string? Link { get; init; }

    /// <summary>The run as JSON.</summary>
    /// <returns>The JSON object, with only the flags that are set.</returns>
    public JsonObject ToJson()
    {
        var json = new JsonObject { ["text"] = Text };
        if (Bold)
        {
            json["bold"] = true;
        }

        if (Italic)
        {
            json["italic"] = true;
        }

        if (Code)
        {
            json["code"] = true;
        }

        if (Link is not null)
        {
            json["link"] = Link;
        }

        return json;
    }

    /// <summary>The runs' text joined, without emphasis.</summary>
    /// <param name="runs">The runs.</param>
    /// <returns>The plain text.</returns>
    public static string Plain(IEnumerable<TextRun> runs) => string.Concat(runs.Select(run => run.Text));

    internal static JsonArray Json(IEnumerable<TextRun> runs) => new([.. runs.Select(run => (JsonNode)run.ToJson())]);
}

/// <summary>A block of a <see cref="DocumentPlan"/>: a heading, paragraph, list, table or chart. The set is closed.</summary>
public abstract record DocumentBlock
{
    private protected DocumentBlock()
    {
    }

    /// <summary>The block as JSON, with its kind.</summary>
    /// <returns>The JSON object.</returns>
    public abstract JsonObject ToJson();
}

/// <summary>A heading.</summary>
/// <param name="Level">From 1 (largest) to 6.</param>
/// <param name="Runs">Its text.</param>
public sealed record HeadingBlock(int Level, IReadOnlyList<TextRun> Runs) : DocumentBlock
{
    /// <inheritdoc />
    public override JsonObject ToJson() => new() { ["kind"] = "heading", ["level"] = Level, ["runs"] = TextRun.Json(Runs) };
}

/// <summary>A paragraph. A paragraph of code runs only is a code block.</summary>
/// <param name="Runs">Its text.</param>
public sealed record ParagraphBlock(IReadOnlyList<TextRun> Runs) : DocumentBlock
{
    /// <summary>Whether every run is code: a code block, drawn line by line in a fixed-width face.</summary>
    public bool IsCode => Runs.Count > 0 && Runs.All(run => run.Code);

    /// <inheritdoc />
    public override JsonObject ToJson() => new() { ["kind"] = "paragraph", ["runs"] = TextRun.Json(Runs) };
}

/// <summary>A bulleted or numbered list, one level deep.</summary>
/// <param name="Ordered">Whether it is numbered.</param>
/// <param name="Items">Each item's text.</param>
public sealed record ListBlock(bool Ordered, IReadOnlyList<IReadOnlyList<TextRun>> Items) : DocumentBlock
{
    /// <inheritdoc />
    public override JsonObject ToJson() => new()
    {
        ["kind"] = "list",
        ["ordered"] = Ordered,
        ["items"] = new JsonArray([.. Items.Select(item => (JsonNode)TextRun.Json(item))]),
    };
}

/// <summary>A table of text cells, already masked where a column is Confidential.</summary>
/// <param name="Caption">Its caption, such as the table's name; may be empty.</param>
/// <param name="Header">The column names.</param>
/// <param name="Rows">The rows, each with one cell per column.</param>
public sealed record TableBlock(string Caption, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows) : DocumentBlock
{
    /// <summary>The most rows a table block holds; Document Writer cuts longer tables and says so.</summary>
    public const int MaxRows = 2_000;

    /// <summary>Which columns hold numbers, drawn aligned right; empty when unknown.</summary>
    public IReadOnlyList<bool> NumberColumns { get; init; } = [];

    /// <summary>Whether a column holds numbers.</summary>
    /// <param name="column">The column's position.</param>
    /// <returns>Whether it is drawn aligned right.</returns>
    public bool IsNumber(int column) => column < NumberColumns.Count && NumberColumns[column];

    /// <summary>A table block from a table: its name as the caption, its cells as text, Confidential cells masked (DEC-079).</summary>
    /// <param name="table">The table.</param>
    /// <returns>The block, with at most <see cref="MaxRows"/> rows.</returns>
    public static TableBlock From(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new TableBlock(
            table.Name,
            [.. table.Columns.Select(column => column.Name)],
            [.. table.Rows.Take(MaxRows).Select(row => (IReadOnlyList<string>)[.. table.Columns.Select((column, i) => SensitivityHints.CellText(column, row[i]))])])
        {
            NumberColumns = [.. table.Columns.Select(column => column.Type == ColumnType.Number && column.Sensitivity != Sensitivity.Confidential)],
        };
    }

    /// <inheritdoc />
    public override JsonObject ToJson() => new()
    {
        ["kind"] = "table",
        ["caption"] = Caption,
        ["header"] = new JsonArray([.. Header.Select(name => (JsonNode)name)]),
        ["rows"] = new JsonArray([.. Rows.Select(row => (JsonNode)new JsonArray([.. row.Select(cell => (JsonNode)cell)]))]),
        ["numbers"] = new JsonArray([.. NumberColumns.Select(number => (JsonNode)number)]),
    };
}

/// <summary>A chart, from its spec: Word gets a native chart with its data, PDF a vector drawing, Markdown its data as a table.</summary>
/// <param name="Spec">What the chart shows.</param>
public sealed record ChartBlock(ChartSpec Spec) : DocumentBlock
{
    /// <summary>The chart's data as a table block: the labels, then one column per series.</summary>
    /// <returns>The table block, captioned with the chart's title.</returns>
    public TableBlock AsTable()
    {
        var header = new List<string> { Spec.XLabel.Length > 0 ? Spec.XLabel : "Label" };
        header.AddRange(Spec.Series.Select(series => series.Name));
        var rows = Spec.Labels.Select((label, i) => (IReadOnlyList<string>)[label, .. Spec.Series.Select(series => series.Values[i] is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty)]).ToList();
        return new TableBlock(Spec.Title, header, rows) { NumberColumns = [false, .. Spec.Series.Select(_ => true)] };
    }

    /// <inheritdoc />
    public override JsonObject ToJson() => new()
    {
        ["kind"] = "chart",
        ["chartKind"] = Spec.Kind.ToString(),
        ["title"] = Spec.Title,
        ["x"] = Spec.XLabel,
        ["y"] = Spec.YLabel,
        ["labels"] = new JsonArray([.. Spec.Labels.Select(label => (JsonNode)label)]),
        ["series"] = new JsonArray([.. Spec.Series.Select(series => (JsonNode)new JsonObject
        {
            ["name"] = series.Name,
            ["values"] = new JsonArray([.. series.Values.Select(value => value is null ? null : (JsonNode)value.Value)]),
        })]),
        ["xValues"] = Spec.X is null ? null : new JsonArray([.. Spec.X.Select(value => value is null ? null : (JsonNode)value.Value)]),
    };
}

/// <summary>The link rule of documents (R3.3): only http, https and mailto addresses become links.</summary>
public static class DocumentLinks
{
    /// <summary>The longest address kept as a link.</summary>
    public const int MaxLength = 2048;

    /// <summary>Whether an address may be a link in a document.</summary>
    /// <param name="address">The address as written.</param>
    /// <returns>Whether it is an absolute http, https or mailto address without spaces or control characters.</returns>
    public static bool IsAllowed(string? address) =>
        address is { Length: > 0 and <= MaxLength }
        && !address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"')
        && Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto);
}
