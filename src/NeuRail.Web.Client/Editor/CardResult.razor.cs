using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor;

/// <summary>The Show as result switch of a widget's card, with the name the result shows under (R9.4).</summary>
public sealed partial class CardResult
{
    /// <summary>The widget.</summary>
    [Parameter]
    [EditorRequired]
    public EditorNode Node { get; set; } = default!;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    private bool Shows => Session.Model.ShowsResult(Node);

    // One name, or one per output for a node that names its outputs, such as an If / Else from an older workflow.
    private IEnumerable<(string? Port, string Label, string Name)> Names => Node.Result?.Outputs is { Count: > 0 } outputs
        ? outputs.Select((string? Port, string Label, string Name) (pair) => (pair.Key, $"Name of {Node.Outputs.FirstOrDefault(port => port.Id == pair.Key)?.Label ?? pair.Key}", pair.Value))
        : [(null, "Name (optional)", Node.Result?.Name ?? string.Empty)];

    private void Toggle(ChangeEventArgs args) => Session.Model.SetShowsResult(Node.Id, args.Value is true);
}
