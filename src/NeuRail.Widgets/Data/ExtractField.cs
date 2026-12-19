using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Validation;

namespace NeuRail.Widgets.Data;

/// <summary>
/// One field Extract pulls out (R2.11), read from a line of its Fields property: the name, then a type and a
/// description (<c>number: the contract's value in CAD</c>), or an example the type is read from (<c>e.g. 12000</c>).
/// </summary>
/// <param name="Name">The column's name.</param>
/// <param name="Type">The column's type.</param>
/// <param name="Description">What to look for, or the example; may be empty.</param>
internal sealed record ExtractField(string Name, ColumnType Type, string Description)
{
    /// <summary>The type words, as users write them.</summary>
    public static readonly IReadOnlyDictionary<string, ColumnType> TypeWords = new Dictionary<string, ColumnType>(StringComparer.OrdinalIgnoreCase)
    {
        ["text"] = ColumnType.Text,
        ["number"] = ColumnType.Number,
        ["date"] = ColumnType.Date,
        ["yes/no"] = ColumnType.YesNo,
    };

    /// <summary>Reads a field from its name and its line, or says what's wrong.</summary>
    /// <param name="name">The field's name.</param>
    /// <param name="spec">Its type and description, or its example.</param>
    /// <param name="path">The property path for an issue, such as <c>fields.valueCad</c>.</param>
    /// <param name="issue">What's wrong, when it can't be read.</param>
    /// <returns>The field, or <see langword="null"/>.</returns>
    public static ExtractField? Parse(string name, string? spec, string path, out ValidationIssue? issue)
    {
        issue = null;
        name = name.Trim();
        if (!ReferenceNames.IsValid(name))
        {
            issue = Error($"\"{name}\" can't be a field name: formulas use it, as in Contracts.{name}.", ReferenceNames.Rule, path);
            return null;
        }

        var text = (spec ?? string.Empty).Trim();
        foreach (var marker in new[] { "e.g.", "example:" })
        {
            if (text.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
            {
                var example = text[marker.Length..].Trim();
                return example.Length == 0
                    ? Fail(out issue, $"The field \"{name}\" gives no example.", "Write an example after \"e.g.\", such as e.g. 12000.", path)
                    : new ExtractField(name, TypeOfExample(example), "for example: " + example);
            }
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var word = (colon < 0 ? text : text[..colon]).Trim();
        if (!TypeWords.TryGetValue(word, out var type))
        {
            var closest = Suggestions.Closest(word, TypeWords.Keys);
            return Fail(
                out issue,
                word.Length == 0 ? $"The field \"{name}\" has no type." : $"\"{word}\" isn't a type for the field \"{name}\".",
                (closest is null || word.Length == 0 ? string.Empty : $"Did you mean \"{closest}\"? ")
                    + "Write text, number, date or yes/no, then a colon and what to look for, such as number: the contract's value; or an example, such as e.g. 12000.",
                path);
        }

        return new ExtractField(name, type, colon < 0 ? string.Empty : text[(colon + 1)..].Trim());
    }

    /// <summary>The type an example shows: a number, a <c>yyyy-MM-dd</c> date, yes or no, or else text.</summary>
    /// <param name="example">The example.</param>
    /// <returns>The type.</returns>
    public static ColumnType TypeOfExample(string example) =>
        decimal.TryParse(example, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ? ColumnType.Number
        : DateTime.TryParseExact(example, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? ColumnType.Date
        : example.ToLowerInvariant() is "yes" or "no" or "true" or "false" ? ColumnType.YesNo
        : ColumnType.Text;

    /// <summary>The type as the prompt and the users write it.</summary>
    public string TypeWord => TypeWords.First(pair => pair.Value == Type).Key;

    private static ExtractField? Fail(out ValidationIssue? issue, string message, string recommendation, string path)
    {
        issue = Error(message, recommendation, path);
        return null;
    }

    private static ValidationIssue Error(string message, string recommendation, string path) =>
        ValidationIssue.Error(IssueCodes.InvalidPropertyValue, message, recommendation).AtPath(path);
}
