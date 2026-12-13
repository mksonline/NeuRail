namespace Flowchemy.Web.Client.Editor.Properties;

/// <summary>
/// Picks a tool by name (<c>Editors.Tool</c>, R1.37). Picking one adds a named input ("+ input") for each input the tool
/// declares, on the widget's input that takes several links, so the designer only has to link them.
/// </summary>
public sealed partial class ToolPropertyEditor
{
    // A name typed in an imported file stays listed, so the field shows it even when no tool has it.
    private IEnumerable<string> Names
    {
        get
        {
            var names = Session.Tools.Select(tool => tool.Name).ToList();
            return Text.Length > 0 && !names.Contains(Text, StringComparer.OrdinalIgnoreCase) ? [.. names, Text] : names;
        }
    }

    private string Helper => Session.Tools.FirstOrDefault(tool => string.Equals(tool.Name, Text, StringComparison.OrdinalIgnoreCase)) is { } tool
        ? $"Inputs: {(tool.Inputs.Count == 0 ? "none" : string.Join(", ", tool.Inputs.Select(port => port.Name)))}. Outputs: {(tool.Outputs.Count == 0 ? "none" : string.Join(", ", tool.Outputs.Select(port => port.Name)))}."
        : Session.Tools.Count == 0 ? "No tools yet: the administrator adds them on the Tools page." : "The tool's inputs become named inputs on this widget.";

    private void Pick(string? name)
    {
        SetText(name);
        if (Session.Tools.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } tool
            || Node.Descriptor?.Inputs.FirstOrDefault(input => input.Multiple) is not { } port)
        {
            return;
        }

        foreach (var input in tool.Inputs)
        {
            // An input that is already there, or a name the editor's rule refuses, is left as it is.
            _ = Session.Model.AddNamedInput(Node.Id, port.Id, input.Name);
        }
    }
}
