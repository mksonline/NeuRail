using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The changes since NeuRail's guess, which the text tab shows instead of the text.</summary>
public sealed partial class OntologyChangesList
{
    /// <summary>The editor's state.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>The thing to show the changes of; <see langword="null"/> for all.</summary>
    [Parameter]
    public string? Thing { get; set; }

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Raised when someone resets a thing to the guess.</summary>
    [Parameter]
    public EventCallback<string> Reset { get; set; }

    private IReadOnlyList<OntologyThingChanges> Shown => Thing is null ? Model.Changes() : [.. Model.Changes().Where(change => change.Thing == Thing)];
}
