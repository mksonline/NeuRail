using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Data;

/// <summary>
/// Extract's values as inferences, and the user's corrections of them (spec §5, §7, DEC-093): one inference per value,
/// subject <c>&lt;document&gt;.&lt;field&gt;</c> (with <c>.r&lt;NN&gt;</c> per row when a document gives several), kind
/// <see cref="Kind"/>, its confidence from the line it cites, number alternatives from that line and its neighbours, and
/// an anchor of the document's text and the field, so a correction goes stale when the document changes.
/// </summary>
internal static partial class ExtractDecisions
{
    /// <summary>The inference kind of an extracted value.</summary>
    public const string Kind = "value";

    /// <summary>The rule that scores a value against the line it cites.</summary>
    public const string ConfidenceRule = "rule:cited-line@1";

    private const int FieldSlugLength = 16;

    /// <summary>The subject of one value.</summary>
    /// <param name="document">The document's name.</param>
    /// <param name="field">The field.</param>
    /// <param name="row">The row's index within the document, when a document gives several rows; else <see langword="null"/>.</param>
    /// <returns>The subject.</returns>
    public static string Subject(string document, ExtractField field, int? row)
    {
        var fieldPart = ArtifactNames.Slug(field.Name, FieldSlugLength, "field");
        var rowPart = row is { } index ? $".r{index + 1:00}" : string.Empty;
        var room = ArtifactNames.MaxSubjectLength - fieldPart.Length - rowPart.Length - 1;
        return $"{ArtifactNames.Slug(document, room, "document")}{rowPart}.{fieldPart}";
    }

    /// <summary>The subject of a document's inferences artifact.</summary>
    /// <param name="document">The document's name.</param>
    /// <returns>The subject.</returns>
    public static string DocumentSubject(string document) => ArtifactNames.Subject(document, "document");

    /// <summary>The anchor of a field in a document: its text and the field's name and type.</summary>
    /// <param name="document">The document's name.</param>
    /// <param name="lines">Its lines as the model read them.</param>
    /// <param name="field">The field.</param>
    /// <returns>A SHA-256 hash.</returns>
    public static string Anchor(string document, IReadOnlyList<string> lines, ExtractField field) => CanonicalJson.Hash(new JsonObject
    {
        ["document"] = document,
        ["text"] = ArtifactHash.OfText(string.Join('\n', lines)),
        ["field"] = field.Name,
        ["type"] = field.TypeWord,
    });

    /// <summary>One value as an inference.</summary>
    /// <param name="document">The document's name.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The value the model gave, typed; <see langword="null"/> when not stated.</param>
    /// <param name="line">The line it cites, from 1, if any.</param>
    /// <param name="row">The row's index when a document gives several rows.</param>
    /// <param name="modelId">The model's id.</param>
    /// <returns>The inference.</returns>
    public static Inference Infer(string document, IReadOnlyList<string> lines, ExtractField field, object? value, int? line, int? row, string? modelId)
    {
        var cited = line is { } n && n >= 1 && n <= lines.Count ? lines[n - 1].Trim() : null;
        var rowText = row is { } index ? $" (row {index + 1})" : string.Empty;
        return new Inference(
            Subject(document, field, row),
            Kind,
            $"What is \"{field.Name}\" in {document}{rowText}?",
            Text(value),
            $"model:{(string.IsNullOrWhiteSpace(modelId) ? "default" : modelId)}")
        {
            Confidence = Confidence(value, cited),
            Alternatives = value is decimal number && line is { } at ? Alternatives(lines, at, number) : [],
            Evidence = cited is null ? [] : [new InferenceEvidence($"{document} › line {line}", cited)],
            Anchor = Anchor(document, lines, field),
            Warning = value is null ? Core.Validation.IssueCodes.EmptyCitedValues : null,
        };
    }

    /// <summary>
    /// How sure a value is, by <see cref="ConfidenceRule"/>: written on the line it cites 0.9, a cited line without it 0.6,
    /// no line 0.3, not stated 0.5.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="cited">The cited line's text, if any.</param>
    /// <returns>The confidence.</returns>
    public static double Confidence(object? value, string? cited) => (value, cited) switch
    {
        (null, _) => 0.5,
        (_, null) => 0.3,
        (decimal number, { } line) => ExtractReply.OnLine(number, line) ? 0.9 : 0.6,
        (DateTimeOffset date, { } line) => ExtractReply.DateOnLine(date, line) ? 0.9 : 0.6,
        (bool, _) => 0.6,
        (_, { } line) => line.Contains(Text(value)!, StringComparison.OrdinalIgnoreCase) ? 0.9 : 0.6,
    };

    /// <summary>A typed value as text: numbers invariant, dates <c>yyyy-MM-dd</c>, yes/no as <c>yes</c> or <c>no</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    public static string? Text(object? value) => value switch
    {
        null => null,
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool flag => flag ? "yes" : "no",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    /// <summary>Reads a corrected value as a field's type.</summary>
    /// <param name="text">The value the user chose or typed.</param>
    /// <param name="type">The field's type.</param>
    /// <param name="value">The typed value; <see langword="null"/> for empty text.</param>
    /// <returns>Whether the text fits the type.</returns>
    public static bool TryParse(string text, ColumnType type, out object? value)
    {
        value = null;
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        switch (type)
        {
            case ColumnType.Number when decimal.TryParse(trimmed.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number):
                value = number;
                return true;
            case ColumnType.Date when DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date):
                value = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.Zero);
                return true;
            case ColumnType.YesNo when trimmed.ToLowerInvariant() is "yes" or "true" or "no" or "false":
                value = trimmed.ToLowerInvariant() is "yes" or "true";
                return true;
            case ColumnType.Text:
                value = trimmed.Length > TableLimits.MaxCellLength ? trimmed[..TableLimits.MaxCellLength] : trimmed;
                return true;
            default:
                return false;
        }
    }

    // Other numbers on the cited line and the two lines around it, nearest first: what the model may have meant instead.
    private static List<InferenceAlternative> Alternatives(IReadOnlyList<string> lines, int line, decimal answer)
    {
        var found = new List<InferenceAlternative>();
        var seen = new HashSet<decimal> { answer };
        foreach (var at in new[] { line, line - 1, line + 1, line - 2, line + 2 }.Where(at => at >= 1 && at <= lines.Count))
        {
            foreach (Match match in Number().Matches(lines[at - 1]))
            {
                if (decimal.TryParse(match.Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    && seen.Add(number) && found.Count < Inference.MaxAlternatives)
                {
                    found.Add(new InferenceAlternative(number.ToString("G29", CultureInfo.InvariantCulture), Math.Round(0.5 / (1 + Math.Abs(at - line)), 2)));
                }
            }
        }

        return found;
    }

    [GeneratedRegex(@"\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Number();
}
