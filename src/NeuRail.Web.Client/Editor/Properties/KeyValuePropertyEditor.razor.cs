using System.Text.Json.Nodes;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>A table of names and text values (R1.18), such as Prompt Template's extra placeholders.</summary>
public sealed partial class KeyValuePropertyEditor
{
    // Rows being typed: a new row has no name yet, so it lives here until it gets one.
    private List<KeyValuePair<string, string>>? _rows;

    private List<KeyValuePair<string, string>> Rows => _rows ??= [.. (Value as JsonObject ?? []).Select(pair =>
        KeyValuePair.Create(pair.Key, pair.Value is JsonValue text && text.TryGetValue<string>(out var value) ? value : string.Empty))];

    private void AddRow() => Rows.Add(KeyValuePair.Create(string.Empty, string.Empty));

    private void RemoveRow(int index)
    {
        Rows.RemoveAt(index);
        Save();
    }

    private void SetRow(int index, string? key, string? value)
    {
        Rows[index] = KeyValuePair.Create(key?.Trim() ?? string.Empty, value ?? string.Empty);
        Save();
    }

    // Rows without a name aren't saved; the last row of a repeated name wins, as in the stored object.
    private void Save()
    {
        var table = new JsonObject();
        foreach (var (key, value) in Rows.Where(row => row.Key.Length > 0))
        {
            table[key] = value;
        }

        Set(table.Count == 0 ? null : table);
    }
}
