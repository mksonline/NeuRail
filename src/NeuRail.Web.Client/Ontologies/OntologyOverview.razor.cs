using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details when nothing is selected: the whole ontology.</summary>
public sealed partial class OntologyOverview
{
    // A list this long is read; a longer one is searched, and building all of it would slow the graph down as it opens.
    private const int First = 30;

    private bool _allThings;
    private bool _allLinks;

    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>Its picture.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks a thing or a link.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    /// <summary>Raised when someone presses Check on data.</summary>
    [Parameter]
    public EventCallback Check { get; set; }

    /// <summary>Whether Check on data can run now.</summary>
    [Parameter]
    public bool CanCheck { get; set; }

    /// <summary>Whether it is running.</summary>
    [Parameter]
    public bool Checking { get; set; }

    /// <summary>Why the last one failed.</summary>
    [Parameter]
    public string? CheckProblem { get; set; }

    /// <summary>What the last one found.</summary>
    [Parameter]
    public OntologySampleReport? Report { get; set; }

    private IReadOnlyList<GraphBox> Sources => Graph.Boxes;

    private int Confirmed => Document.Classes.Values.Count(thing => thing.IsConfirmed);

    private string CoverageText => Document.Classes.Count == 0 ? "Nothing described yet" : $"Chat understands {Confirmed} of {OntologyGraph.Count(Document.Classes.Count, "thing")}";

    private string RingStyle => FormattableString.Invariant($"stroke-dasharray:{(Document.Classes.Count == 0 ? 0 : 97.4 * Confirmed / Document.Classes.Count):0.#} 97.4");
}
