using System.Globalization;
using System.Text.Json.Serialization;
using NeuRail.Core.References;

namespace NeuRail.Core.Variables;

/// <summary>
/// Infers a variable's type from its value (owner decision Q18): <c>true</c> or <c>false</c> (any case) is
/// <see cref="VariableType.YesNo"/>, a number written with a dot as the decimal sign (<c>42</c>, <c>-3.5</c>,
/// <c>1e3</c>) is <see cref="VariableType.Number"/>, and anything else is <see cref="VariableType.Text"/>. Spaces
/// around the value don't count.
/// </summary>
public static class VariableTypes
{
    /// <summary>The longest value of a variable, unless its type is <see cref="VariableType.LongText"/>.</summary>
    public const int MaxLength = 4_000;

    /// <summary>The longest value of a <see cref="VariableType.LongText"/> variable (R9.11).</summary>
    public const int MaxLongLength = 100_000;

    /// <summary>The types a person can choose, in the order to offer them.</summary>
    public static IReadOnlyList<VariableType> All { get; } = [VariableType.Text, VariableType.LongText, VariableType.Number, VariableType.YesNo];

    /// <summary>The longest value a type takes.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The number of characters.</returns>
    public static int MaxLengthOf(VariableType type) => type == VariableType.LongText ? MaxLongLength : MaxLength;

    /// <summary>Checks a value against a type: its length, its form, and that it holds no reference.</summary>
    /// <param name="type">The type.</param>
    /// <param name="value">The value.</param>
    /// <param name="mayRefer">Whether it may use <c>$var:Name</c>; its form is then checked once that is filled in.</param>
    /// <returns>What is wrong, as the end of a sentence about the value, or <see langword="null"/> when it fits.</returns>
    public static string? Problem(VariableType type, string value, bool mayRefer = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > MaxLengthOf(type))
        {
            var longer = type == VariableType.Text ? " Choose Long text for more." : string.Empty;
            return $"is longer than {MaxLengthOf(type):N0} characters.{longer}";
        }

        var refers = mayRefer && ReferenceSyntax.Variable.HasReferences(value);
        if (ReferenceSyntax.All.FirstOrDefault(syntax => !(mayRefer && syntax == ReferenceSyntax.Variable) && syntax.HasReferences(value)) is { } reference)
        {
            return $"contains {reference.Prefix}, which a variable can't hold.";
        }

        return type switch
        {
            VariableType.Number when !refers && (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
                => "must be a number, written with a dot, such as 0.10.",
            VariableType.YesNo when !refers && !bool.TryParse(value.Trim(), out _) => "must be true or false.",
            _ => null,
        };
    }

    /// <summary>The type's name in JSON: <c>text</c>, <c>longText</c>, <c>number</c> or <c>yesNo</c>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The name.</returns>
    public static string JsonName(VariableType type) => type switch
    {
        VariableType.LongText => "longText",
        VariableType.Number => "number",
        VariableType.YesNo => "yesNo",
        _ => "text",
    };

    /// <summary>The type a JSON name stands for.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The type, or <see langword="null"/> when no type has that name.</returns>
    public static VariableType? FromJsonName(string? name) => name switch
    {
        "text" => VariableType.Text,
        "longText" => VariableType.LongText,
        "number" => VariableType.Number,
        "yesNo" => VariableType.YesNo,
        _ => null,
    };

    /// <summary>The type of a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The inferred type.</returns>
    public static VariableType Infer(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = value.Trim();
        if (bool.TryParse(text, out _))
        {
            return VariableType.YesNo;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? VariableType.Number
            : VariableType.Text;
    }

    /// <summary>The type's name as the pages show it.</summary>
    /// <param name="type">The type.</param>
    /// <returns>"Text", "Long text", "Number" or "Yes/no".</returns>
    public static string Label(VariableType type) => type switch
    {
        VariableType.LongText => "Long text",
        VariableType.Number => "Number",
        VariableType.YesNo => "Yes/no",
        _ => "Text",
    };
}

/// <summary>A variable's type; JSON says <c>text</c>, <c>longText</c>, <c>number</c> or <c>yesNo</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VariableType>))]
public enum VariableType
{
    /// <summary>Any text.</summary>
    [JsonStringEnumMemberName("text")]
    Text,

    /// <summary>A number, such as <c>42</c> or <c>-3.5</c>.</summary>
    [JsonStringEnumMemberName("number")]
    Number,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    [JsonStringEnumMemberName("yesNo")]
    YesNo,

    /// <summary>Text of up to <see cref="VariableTypes.MaxLongLength"/> characters; never inferred, always chosen (R9.11).</summary>
    [JsonStringEnumMemberName("longText")]
    LongText,
}
