using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Reads a JSON number whatever .NET type holds it: a value parsed from text, or one created from an <see cref="int"/>,
/// <see cref="long"/> or <see cref="double"/>, which <see cref="JsonValue.TryGetValue{T}"/> converts only to its own type.
/// </summary>
public static class JsonNumbers
{
    /// <summary>Reads a number.</summary>
    /// <param name="node">The JSON value.</param>
    /// <param name="number">The number, when the method returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> when the value is a JSON number.</returns>
    public static bool TryGetDouble(JsonNode? node, out double number)
    {
        number = 0;
        return node is JsonValue value
            && value.GetValueKind() == JsonValueKind.Number
            && double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
    }
}
