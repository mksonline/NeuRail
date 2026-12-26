using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Data;

/// <summary>How Data writes its rows as text (R10.14).</summary>
public enum DataFormat
{
    /// <summary>A JSON list with one object per row.</summary>
    Json,

    /// <summary>An XML document with one <c>row</c> element per row.</summary>
    Xml,
}

/// <summary>
/// Writes a table of fields as JSON or XML (R10.14, DEC-174): a list with one entry per row and a value per field, typed
/// as the field is. A number is a number, a date is <c>yyyy-MM-dd</c>, yes/no is <c>true</c> or <c>false</c>, and a value
/// the documents don't state is <c>null</c> in JSON and an empty element in XML.
/// </summary>
internal static class DataText
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The rows as a JSON list of objects.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The JSON text.</returns>
    public static string Json(Table table)
    {
        var list = new JsonArray();
        foreach (var row in table.Rows)
        {
            var entry = new JsonObject();
            for (var index = 0; index < table.Columns.Count; index++)
            {
                entry[table.Columns[index].Name] = row[index] switch
                {
                    null => null,
                    decimal number => JsonValue.Create(number),
                    bool flag => JsonValue.Create(flag),
                    var value => JsonValue.Create(Table.CellText(value)),
                };
            }

            list.Add(entry);
        }

        return list.ToJsonString(Indented);
    }

    /// <summary>The rows as XML: <c>rows</c>, a <c>row</c> per row, an element per field.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The XML text, with its declaration.</returns>
    public static string Xml(Table table)
    {
        var names = table.Columns.Select(column => XmlConvert.EncodeLocalName(column.Name)).ToList();
        var root = new XElement("rows", table.Rows.Select(row => new XElement("row", names.Select((name, index) => new XElement(name, Text(row[index]))))));
        return new XDeclaration("1.0", "utf-8", null) + Environment.NewLine + root;
    }

    /// <summary>The first value the documents didn't state, for Stop on an empty value.</summary>
    /// <param name="table">The table: its first column names each row's document.</param>
    /// <returns>The document and the field of the first empty value, and how many more are empty; <see langword="null"/> when none is.</returns>
    public static (string Document, string Field, int More)? FirstEmpty(Table table)
    {
        var empty = table.Rows
            .SelectMany(row => table.Columns.Skip(1).Select((column, index) => (Document: Table.CellText(row[0]), Field: column.Name, Value: row[index + 1])))
            .Where(cell => cell.Value is null)
            .ToList();
        return empty.Count == 0 ? null : (empty[0].Document, empty[0].Field, empty.Count - 1);
    }

    // XML text: a number in the invariant culture, a date and yes/no as the JSON form writes them.
    // XML can't hold most control characters, even escaped: a value read from a scan may have one, and it is left out.
    private static string? Text(object? value) => value switch
    {
        null => null,
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        _ => Table.CellText(value) is var text && text.All(XmlConvert.IsXmlChar) ? text : string.Concat(text.Where(XmlConvert.IsXmlChar)),
    };
}
