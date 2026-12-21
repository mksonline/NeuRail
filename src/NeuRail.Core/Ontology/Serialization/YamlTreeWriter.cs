using System.Globalization;
using System.Text;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>
/// Writes a value tree as block YAML: two-space indents, short lists of names in flow style (<c>[a, b]</c>), and any
/// text that YAML could read as something else (<c>yes</c>, <c>0.97</c>, <c>null</c>, <c>2026-03-01</c>) in double
/// quotes, so reading it back gives the same values. No anchors, tags or comments.
/// </summary>
internal static class YamlTreeWriter
{
    private const int FlowWidth = 100;

    // Plain scalars that YAML 1.1 or 1.2 reads as booleans or null.
    private static readonly HashSet<string> Ambiguous = new(StringComparer.OrdinalIgnoreCase)
    {
        "y", "n", "yes", "no", "on", "off", "true", "false", "null", "~",
    };

    public static string Write(OntologyValue root)
    {
        var text = new StringBuilder();
        if (root.Entries.Count == 0)
        {
            return "{}\n";
        }

        Entries(text, root.Entries, 0);
        return text.ToString();
    }

    private static void Entries(StringBuilder text, OntologyMap<OntologyValue> entries, int indent, bool inlineFirst = false)
    {
        foreach (var (key, value) in entries)
        {
            text.Append(' ', inlineFirst ? 0 : indent).Append(Scalar(key, flow: false)).Append(':');
            inlineFirst = false;
            Value(text, value, indent);
        }
    }

    // Writes what follows "key:" (or "-"), ending with a line break.
    private static void Value(StringBuilder text, OntologyValue value, int indent)
    {
        switch (value.Kind)
        {
            case OntologyValueKind.Map when value.Entries.Count > 0:
                text.Append('\n');
                Entries(text, value.Entries, indent + 2);
                break;
            case OntologyValueKind.List when value.Items.Count > 0:
                if (Flow(value) is { } flow && indent + flow.Length < FlowWidth)
                {
                    text.Append(' ').Append(flow).Append('\n');
                    break;
                }

                text.Append('\n');
                foreach (var item in value.Items)
                {
                    text.Append(' ', indent + 2).Append('-');
                    if (item.Kind == OntologyValueKind.Map && item.Entries.Count > 0)
                    {
                        // - key: value, with the mapping's other keys lined up under the first.
                        text.Append(' ');
                        Entries(text, item.Entries, indent + 4, inlineFirst: true);
                    }
                    else
                    {
                        Value(text, item, indent + 2);
                    }
                }

                break;
            default:
                text.Append(' ').Append(Inline(value)).Append('\n');
                break;
        }
    }

    private static string? Flow(OntologyValue list) =>
        list.Items.All(item => item.IsScalar || item.Kind == OntologyValueKind.Null)
            ? "[" + string.Join(", ", list.Items.Select(item => item.Kind == OntologyValueKind.Text ? Scalar(item.Text!, flow: true) : Inline(item))) + "]"
            : null;

    private static string Inline(OntologyValue value) => value.Kind switch
    {
        OntologyValueKind.Text => Scalar(value.Text!, flow: false),
        OntologyValueKind.Null => "null",
        OntologyValueKind.Map => "{}",
        OntologyValueKind.List => "[]",
        _ => value.Text!,
    };

    /// <summary>Text as a YAML scalar: plain when that reads back as the same text, double-quoted otherwise.</summary>
    internal static string Scalar(string text, bool flow) => IsPlain(text, flow) ? text : Quoted(text);

    internal static bool IsPlain(string text, bool flow)
    {
        if (text.Length == 0 || Ambiguous.Contains(text) || !(char.IsLetter(text[0]) || text[0] is '_' or '$') || text[^1] is ' ' or ':')
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!(char.IsLetterOrDigit(c) || c is ' ' or '_' or '.' or '-' or '/' or '$' or '+' || (c == ':' && !flow)))
            {
                return false;
            }
        }

        return !text.Contains(": ", StringComparison.Ordinal) && !text.Contains("  ", StringComparison.Ordinal);
    }

    private static string Quoted(string text)
    {
        var quoted = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '"':
                    quoted.Append("\\\"");
                    break;
                case '\\':
                    quoted.Append("\\\\");
                    break;
                case '\n':
                    quoted.Append("\\n");
                    break;
                case '\r':
                    quoted.Append("\\r");
                    break;
                case '\t':
                    quoted.Append("\\t");
                    break;
                default:
                    if (char.IsControl(c) || c is '\u2028' or '\u2029' or '\uFEFF')
                    {
                        quoted.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        quoted.Append(c);
                    }

                    break;
            }
        }

        return quoted.Append('"').ToString();
    }
}
