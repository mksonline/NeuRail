using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// Writes JSON in one canonical form, in the style of RFC 8785 (DEC-092): object keys sorted by their UTF-16 code units,
/// no white space, numbers in their shortest round-trip form (<c>1.50</c> and <c>1.5</c> are the same number), strings
/// with only the escapes JSON requires, UTF-8. The same content always gives the same bytes, so it hashes the same.
/// </summary>
public static class CanonicalJson
{
    /// <summary>The deepest nesting written, as in documents (<c>ProjectReadOptions.MaxDepth</c>).</summary>
    public const int MaxDepth = 64;

    /// <summary>Writes a JSON value in canonical form.</summary>
    /// <param name="node">The value; <see langword="null"/> is JSON <c>null</c>.</param>
    /// <returns>The canonical text.</returns>
    /// <exception cref="ArgumentException">The value nests deeper than <see cref="MaxDepth"/>, or holds a number that isn't finite.</exception>
    public static string Write(JsonNode? node)
    {
        var text = new StringBuilder();
        Append(text, node, 0);
        return text.ToString();
    }

    /// <summary>Writes a JSON value in canonical form, as UTF-8 bytes.</summary>
    /// <param name="node">The value.</param>
    /// <returns>The canonical UTF-8 bytes.</returns>
    /// <exception cref="ArgumentException">The value nests too deep or holds a number that isn't finite.</exception>
    public static byte[] Serialize(JsonNode? node) => Encoding.UTF8.GetBytes(Write(node));

    /// <summary>The SHA-256 of a value's canonical form, as lowercase hexadecimal.</summary>
    /// <param name="node">The value.</param>
    /// <returns>The hash.</returns>
    /// <exception cref="ArgumentException">The value nests too deep or holds a number that isn't finite.</exception>
    public static string Hash(JsonNode? node) => ArtifactHash.Of(Serialize(node));

    private static void Append(StringBuilder text, JsonNode? node, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new ArgumentException($"The JSON nests deeper than {MaxDepth} levels.", nameof(node));
        }

        switch (node)
        {
            case null:
                text.Append("null");
                break;
            case JsonObject obj:
                text.Append('{');
                var first = true;
                foreach (var (name, value) in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    text.Append(first ? string.Empty : ",");
                    first = false;
                    AppendString(text, name);
                    text.Append(':');
                    Append(text, value, depth + 1);
                }

                text.Append('}');
                break;
            case JsonArray array:
                text.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    text.Append(i == 0 ? string.Empty : ",");
                    Append(text, array[i], depth + 1);
                }

                text.Append(']');
                break;
            default:
                AppendValue(text, node.AsValue());
                break;
        }
    }

    private static void AppendValue(StringBuilder text, JsonValue value)
    {
        switch (value.GetValueKind())
        {
            case JsonValueKind.String:
                AppendString(text, value.TryGetValue<string>(out var plain) ? plain : StringOf(value));
                break;
            case JsonValueKind.Number:
                text.Append(Number(value.ToJsonString()));
                break;
            case JsonValueKind.True:
                text.Append("true");
                break;
            case JsonValueKind.False:
                text.Append("false");
                break;
            default:
                text.Append("null");
                break;
        }
    }

    // A value that writes itself as a JSON string, such as a date.
    private static string StringOf(JsonValue value)
    {
        using var document = JsonDocument.Parse(value.ToJsonString());
        return document.RootElement.GetString() ?? string.Empty;
    }

    // The number as written by JSON, normalized through a double: integers without exponent below 1e21, others in their
    // shortest round-trip form with a lower-case exponent and no '+' or leading zeros in it.
    private static string Number(string written)
    {
        var number = double.Parse(written, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number))
        {
            throw new ArgumentException("A number in the JSON isn't finite.", nameof(written));
        }

        if (number == 0)
        {
            return "0";
        }

        if (Math.Floor(number) == number && Math.Abs(number) < 1e21)
        {
            return number.ToString("0", CultureInfo.InvariantCulture);
        }

        var round = number.ToString("R", CultureInfo.InvariantCulture);
        var e = round.IndexOf('E', StringComparison.Ordinal);
        if (e < 0)
        {
            return round;
        }

        var exponent = int.Parse(round[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return round[..e] + "e" + (exponent < 0 ? "-" : string.Empty) + Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"':
                    text.Append("\\\"");
                    break;
                case '\\':
                    text.Append("\\\\");
                    break;
                case '\b':
                    text.Append("\\b");
                    break;
                case '\f':
                    text.Append("\\f");
                    break;
                case '\n':
                    text.Append("\\n");
                    break;
                case '\r':
                    text.Append("\\r");
                    break;
                case '\t':
                    text.Append("\\t");
                    break;
                case < ' ':
                    text.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}");
                    break;
                default:
                    text.Append(c);
                    break;
            }
        }

        text.Append('"');
    }
}
