using System.Globalization;
using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details of a link.</summary>
public sealed partial class LinkDetails
{
    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>Its picture.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>The thing that holds the link.</summary>
    [Parameter]
    [EditorRequired]
    public string Thing { get; set; } = default!;

    /// <summary>The link.</summary>
    [Parameter]
    [EditorRequired]
    public string Link { get; set; } = default!;

    /// <summary>What the last Check on data found.</summary>
    [Parameter]
    public OntologySampleReport? Report { get; set; }

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks one of its ends.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    private GraphEdge Edge => Graph.Edges.First(edge => edge.Selection == OntologySelection.OfLink(Thing, Link));

    private OntologySlot Slot => Document.SlotOf(Thing, Link)!;

    private string StateText
    {
        get
        {
            if (Edge.State == GraphState.Confirmed)
            {
                return "Confirmed: Chat joins on it.";
            }

            // The link may be confirmed itself and still wait for a thing that isn't.
            var waits = new[] { Thing, Edge.Target }.Distinct().Where(thing => !Document.Classes[thing].IsConfirmed).ToList();
            var draft = string.Equals(Slot.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);
            return draft || waits.Count == 0 ? "A draft: Chat ignores it." : $"Chat ignores it while {string.Join(" and ", waits)} {(waits.Count == 1 ? "is a draft" : "are drafts")}.";
        }
    }

    private OntologyLinkMatch? Measured => Report?.Links.FirstOrDefault(match => match.Thing == Thing && match.Link == Link && match.Checked > 0);

    private double? Ratio => Measured?.Ratio
        ?? (double.TryParse(Slot.Annotation(OntologyAnnotations.Match), NumberStyles.Float, CultureInfo.InvariantCulture, out var saved) ? saved : null);

    private string MatchedOn
    {
        get
        {
            var held = $"{Thing}'s {Slot.Annotation(OntologyAnnotations.Column) ?? Link}";
            var key = Document.SlotNamesOf(Edge.Target).FirstOrDefault(detail => Document.SlotOf(Edge.Target, detail)?.Identifier == true);
            return key is null
                ? $"{held}. {Edge.Target} has no ID detail to match it with."
                : $"{held} with the {Edge.Role ?? Edge.Target}'s {Document.SlotOf(Edge.Target, key)!.Annotation(OntologyAnnotations.Column) ?? key}";
        }
    }

    private string MatchText(double ratio) => Measured is { } measured
        ? string.Create(CultureInfo.InvariantCulture, $"{OntologyMapView.Percent(ratio)}: {measured.Matched} of {measured.Checked} rows match.")
        : $"{OntologyMapView.Percent(ratio)} matched when it was last measured.";
}
