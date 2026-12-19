using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace NeuRail.Core.Ontology.Serialization;

/// <summary>Writes a value tree as indented JSON (two spaces, <c>\n</c> line breaks), numbers exactly as read.</summary>
internal static class JsonTreeWriter
{
    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        NewLine = "\n",

        // The text goes to an editor or a file, never into HTML, so letters such as é stay readable.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = OntologyLimits.MaxDepth + 2,
    };

    public static string Write(OntologyValue root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            Value(writer, root);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void Value(Utf8JsonWriter writer, OntologyValue value)
    {
        switch (value.Kind)
        {
            case OntologyValueKind.Map:
                writer.WriteStartObject();
                foreach (var (key, entry) in value.Entries)
                {
                    writer.WritePropertyName(key);
                    Value(writer, entry);
                }

                writer.WriteEndObject();
                break;
            case OntologyValueKind.List:
                writer.WriteStartArray();
                foreach (var item in value.Items)
                {
                    Value(writer, item);
                }

                writer.WriteEndArray();
                break;
            case OntologyValueKind.Text:
                writer.WriteStringValue(value.Text);
                break;
            case OntologyValueKind.Number:
                writer.WriteRawValue(value.Text!);
                break;
            case OntologyValueKind.Boolean:
                writer.WriteBooleanValue(value.Text == "true");
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
