using System.Text;
using System.Text.Json;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>Reads JSON into a <see cref="Node"/> tree with lines and columns, through <see cref="Utf8JsonReader"/>.</summary>
internal sealed class JsonTreeReader
{
    private readonly byte[] _bytes;
    private readonly List<int> _lineStarts = [0];

    private JsonTreeReader(string text)
    {
        _bytes = Encoding.UTF8.GetBytes(text);
        for (var i = 0; i < _bytes.Length; i++)
        {
            if (_bytes[i] == (byte)'\n')
            {
                _lineStarts.Add(i + 1);
            }
        }
    }

    /// <summary>Reads a JSON document.</summary>
    /// <param name="text">The JSON.</param>
    /// <param name="issues">Receives the problems found.</param>
    /// <returns>The root, or <see langword="null"/> when the text can't be read.</returns>
    public static Node? Read(string text, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            issues.Add(ValidationIssue.Error(IssueCodes.OntologyNotAMapping, "The ontology is empty.", "Start with { \"name\": …, \"classes\": { … } }.") with { Line = 1, Column = 1 });
            return null;
        }

        var tree = new JsonTreeReader(text);
        var reader = new Utf8JsonReader(tree._bytes, new JsonReaderOptions { MaxDepth = OntologyLimits.MaxDepth + 1 });
        try
        {
            reader.Read();
            var root = tree.Value(ref reader);
            if (reader.Read())
            {
                throw new JsonException("Text follows the end of the document.");
            }

            return root;
        }
        catch (JsonException exception)
        {
            var (line, column) = tree.Position((int)Math.Min(reader.TokenStartIndex, tree._bytes.Length));
            var deep = reader.CurrentDepth >= OntologyLimits.MaxDepth;
            issues.Add(deep
                ? ValidationIssue.Error(IssueCodes.OntologyTooLarge, $"The ontology nests deeper than {OntologyLimits.MaxDepth} levels.", "Flatten the structure.") with { Line = line, Column = column }
                : ValidationIssue.Error(
                        IssueCodes.OntologyUnreadable,
                        $"This isn't valid JSON at line {line}, column {column}: {Message(exception)}",
                        "Check the quotes, commas and brackets around that place.")
                    with
                { Line = line, Column = column });
            return null;
        }
    }

    // System.Text.Json's messages end with the position, which the issue already gives.
    private static string Message(JsonException exception)
    {
        var message = exception.Message;
        var cut = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        return (cut > 0 ? message[..cut] : message).TrimEnd('.', ' ') + ".";
    }

    private Node Value(ref Utf8JsonReader reader)
    {
        var start = (int)reader.TokenStartIndex;
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                {
                    var entries = new List<(ScalarNode, Node)>();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        var keyStart = (int)reader.TokenStartIndex;
                        var key = new ScalarNode(reader.GetString()!, ScalarKind.Quoted, Span(keyStart, (int)reader.BytesConsumed));
                        reader.Read();
                        entries.Add((key, Value(ref reader)));
                    }

                    return new MappingNode(entries, Span(start, (int)reader.BytesConsumed));
                }

            case JsonTokenType.StartArray:
                {
                    var items = new List<Node>();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        items.Add(Value(ref reader));
                    }

                    return new SequenceNode(items, Span(start, (int)reader.BytesConsumed));
                }

            case JsonTokenType.String:
                return new ScalarNode(reader.GetString()!, ScalarKind.Quoted, Span(start, (int)reader.BytesConsumed));
            case JsonTokenType.Number:
                return new ScalarNode(Encoding.UTF8.GetString(reader.ValueSpan), ScalarKind.Number, Span(start, (int)reader.BytesConsumed));
            case JsonTokenType.True or JsonTokenType.False:
                return new ScalarNode(reader.TokenType == JsonTokenType.True ? "true" : "false", ScalarKind.Boolean, Span(start, (int)reader.BytesConsumed));
            default:
                return new ScalarNode("null", ScalarKind.Null, Span(start, (int)reader.BytesConsumed));
        }
    }

    private OntologySpan Span(int start, int end)
    {
        var (line, column) = Position(start);
        var (endLine, endColumn) = Position(end);
        return new OntologySpan(line, column, endLine, endColumn);
    }

    private (int Line, int Column) Position(int offset)
    {
        var line = _lineStarts.BinarySearch(offset);
        if (line < 0)
        {
            line = ~line - 1;
        }

        return (line + 1, Encoding.UTF8.GetCharCount(_bytes, _lineStarts[line], offset - _lineStarts[line]) + 1);
    }
}
