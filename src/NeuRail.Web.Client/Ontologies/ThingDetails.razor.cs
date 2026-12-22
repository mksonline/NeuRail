using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details of a thing.</summary>
public sealed partial class ThingDetails
{
    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>Its picture.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>The thing.</summary>
    [Parameter]
    [EditorRequired]
    public string Thing { get; set; } = default!;

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks one of its links.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    private OntologyClass Definition => Document.Classes[Thing];

    private string Home => Definition.Annotation(OntologyAnnotations.Source) is not { } source ? "Nowhere yet: it has no data."
        : Document.ValuesOf(Thing) is { } column ? $"{ThingLook.SourceName(source)}, one per different value of {Definition.Annotation(OntologyAnnotations.Table)}.{column}"
        : Definition.Annotation(OntologyAnnotations.Table) is { } table ? $"{ThingLook.SourceName(source)}, {table}"
        : ThingLook.SourceName(source);

    private List<Row> Details =>
    [
        .. Document.SlotNamesOf(Thing).Select(name => (name, slot: Document.SlotOf(Thing, name))).Where(each => each.slot is not null && !Document.IsLink(each.slot))
            .Select(each => new Row(each.name, each.slot!.Annotation(OntologyAnnotations.Column) ?? each.name, each.slot.Range ?? Document.DefaultRange ?? "string", Marks(each.name, each.slot))),
    ];

    private List<GraphEdge> Links => [.. Graph.Edges.Where(edge => edge.Thing == Thing || edge.Target == Thing)];

    private string Marks(string name, OntologySlot slot) => string.Join(", ", new[]
    {
        slot.Identifier == true ? "ID" : null,
        slot.Required == true ? "required" : null,
        ThingLook.IsConfidential(name, slot) ? "confidential" : null,
        Definition.IsConfirmed && !Document.IsConfirmed(Thing, name) ? "not used by Chat" : null,
    }.OfType<string>());

    private sealed record Row(string Name, string Column, string Kind, string Marks);
}
