using System.Globalization;
using System.Text.Json.Serialization;

namespace NeuRail.Core.Variables;

/// <summary>
/// Infers a variable's type from its value (owner decision Q18): <c>true</c> or <c>false</c> (any case) is
/// <see cref="VariableType.YesNo"/>, a number written with a dot as the decimal sign (<c>42</c>, <c>-3.5</c>,
/// <c>1e3</c>) is <see cref="VariableType.Number"/>, and anything else is <see cref="VariableType.Text"/>. Spaces
/// around the value don't count.
/// </summary>
public static class VariableTypes
{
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
    /// <returns>"Text", "Number" or "Yes/no".</returns>
    public static string Label(VariableType type) => type switch
    {
        VariableType.Number => "Number",
        VariableType.YesNo => "Yes/no",
        _ => "Text",
    };
}

/// <summary>A variable's inferred type; JSON says <c>text</c>, <c>number</c> or <c>yesNo</c>.</summary>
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
}
