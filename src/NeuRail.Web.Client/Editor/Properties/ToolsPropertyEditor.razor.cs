using System.Text.Json.Nodes;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// Picks the tools a widget's model may call (<c>Editors.Tools</c>, R7.6): the ones chosen, each with whether it only reads
/// and whether it has the network permission, and a list to add another. The names are stored as an array.
/// </summary>
public sealed partial class ToolsPropertyEditor
{
    // A name from an imported file stays listed even when no tool has it, so it can be removed.
    private List<string> Names => Value is JsonArray names
        ? [.. names.OfType<JsonValue>().Select(name => name.TryGetValue<string>(out var text) ? text : null).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)]
        : [];

    private List<(string Name, string Note)> Chosen => [.. Names.Select(name => (name, NoteOf(Find(name))))];

    private List<string> Offered => Names is { Count: < ToolRef.MaxPerWidget } chosen
        ? [.. Session.Tools.Select(tool => tool.Name).Where(name => !chosen.Contains(name, StringComparer.OrdinalIgnoreCase))]
        : [];

    private string? Helper => Session.Tools.Count == 0 ? "No tools yet: the administrator adds them on the Tools page."
        : Names.Count >= ToolRef.MaxPerWidget ? $"At most {ToolRef.MaxPerWidget} tools."
        : null;

    private ToolDto? Find(string name) => Session.Tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string NoteOf(ToolDto? tool) => tool switch
    {
        null => "Not on the Tools page",
        { OnlyReads: true, AllowNetwork: true } => "Only reads · may use the network",
        { OnlyReads: true } => "Only reads",
        { AllowNetwork: true } => "Changes something · may use the network",
        _ => "Changes something",
    };

    private void Add(string? name)
    {
        if (!string.IsNullOrEmpty(name) && Offered.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            SetNames([.. Names, name]);
        }
    }

    private void Remove(string name) => SetNames(Names.Where(each => !string.Equals(each, name, StringComparison.OrdinalIgnoreCase)));

    private void SetNames(IEnumerable<string> names) =>
        Set(names.Select(name => (JsonNode)JsonValue.Create(name)).ToArray() is { Length: > 0 } items ? new JsonArray(items) : null);
}
