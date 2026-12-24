using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details of a thing.</summary>
public sealed partial class ThingDetails
{
    private string? _detail;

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

    /// <summary>The ontology's id, for Peek.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    /// <summary>Raised when a detail is dragged out of the table, and with <see langword="null"/> when it is let go.</summary>
    [Parameter]
    public EventCallback<DraggedDetail?> Dragged { get; set; }

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks one of its links.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    private OntologyClass Definition => Document.Classes[Thing];

    // As a run uses it: with what people said on its source.
    private OntologyDocument Used => Model.Effective ?? Document;

    private IReadOnlyList<string> Said => SourceSays.Of(Document, Used, Thing);

    private string StateText => (Model.IsSource, Definition.IsConfirmed) switch
    {
        _ when SourceSays.IsOff(Document, Used, Thing) => $"{SourceSays.Name(Document, Thing)} turned it off: Chat ignores it.",
        (true, true) => "Confirmed.",
        (true, false) => "NeuRail's draft, not confirmed yet.",
        (_, true) => "Confirmed: Chat uses it.",
        _ => "A draft: Chat ignores it.",
    };

    private string Home => Definition.Annotation(OntologyAnnotations.Source) is not { } source ? "Nowhere yet: it has no data."
        : Document.ValuesOf(Thing) is { } column ? $"{ThingLook.SourceName(source)}, one per different value of {Definition.Annotation(OntologyAnnotations.Table)}.{column}"
        : Definition.Annotation(OntologyAnnotations.Table) is { } table ? $"{ThingLook.SourceName(source)}, {table}"
        : ThingLook.SourceName(source);

    private List<Row> Details =>
    [
        .. Document.SlotNamesOf(Thing).Select(name => (name, slot: Document.SlotOf(Thing, name))).Where(each => each.slot is not null && !Document.IsLink(each.slot))
            .Select(each => new Row(each.name, OntologyNames.ColumnOf(each.name, each.slot!), OntologyKinds.Words(OntologyKinds.Of(Document, each.slot!)), Marks(each.name, Used.SlotOf(Thing, each.name) ?? each.slot!))),
    ];

    private List<GraphEdge> Links => [.. Graph.Edges.Where(edge => edge.Thing == Thing || edge.Target == Thing)];

    private IReadOnlyList<ThingColumn> Unread => ThingColumns.Unread(Document, Model.Suggested, Thing);

    private bool KnowsColumns => ThingColumns.Of(Document, Model.Suggested, Thing).Count > 0;

    // The tables NeuRail found that nothing on the map reads, for a thing without data.
    private IReadOnlyList<string> Tables => Definition.Annotation(OntologyAnnotations.Source) is not null || Model.Suggested is not { } suggested ? []
        : [.. OntologyGraph.NotOnTheMap(Document, suggested).Where(name => suggested.HomeOf(name) is { Column: null })];

    private int Colour => Model.Layout.Things.GetValueOrDefault(Thing)?.Colour ?? 0;

    private bool CanReset => Model.Differs(OntologyScope.ForThing(Thing));

    private string ColourOf(int colour) => ThingColours.Fill(colour, Preferences.Current.Theme == ThemeMode.Dark);

    private string Marks(string name, OntologySlot slot) => string.Join(", ", new[]
    {
        slot.Identifier == true ? "ID" : null,
        slot.Required == true ? "required" : null,
        ThingLook.IsConfidential(name, slot) ? "confidential" : null,
        string.Equals(slot.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase) ? "not used by Chat" : null,
    }.OfType<string>());

    private bool CanDrag(string detail) => !Disabled && !Model.IsSource && OntologyMapEdits.WhyNotAThing(Document, Thing, detail) is null;

    private Task StartDragAsync(string detail) => CanDrag(detail) ? Dragged.InvokeAsync(new DraggedDetail(Thing, detail)) : Task.CompletedTask;

    private void Choose(string detail) => _detail = _detail == detail ? null : detail;

    private Task ConfirmAsync() => EditAsync(document => OntologyMapEdits.Confirm(document, Thing), $"Confirm {Thing}");

    private Task<string?> RenameAsync(string name)
    {
        var to = OntologyMapEdits.NameFrom(name);
        return EditAsync(document => OntologyMapEdits.Rename(document, Thing, to), $"Rename {Thing} to {to}", () => OntologySelection.OfThing(to));
    }

    private Task<string?> DescribeAsync(string text) => EditAsync(document => OntologyMapEdits.Describe(document, Thing, text), $"Describe {Thing}");

    private Task<string?> NameAlsoAsync(string names) => EditAsync(document => OntologyMapEdits.SetAliases(document, Thing, names.Split(',')), $"Change what {Thing} is also called");

    private Task<string?> TieAsync(string table)
    {
        return Model.Suggested?.HomeOf(table) is { } home
            ? EditAsync(document => OntologyMapEdits.TieToData(document, Thing, home.Source, home.Table), $"Tie {Thing} to {home.Table}")
            : Task.FromResult<string?>(null);
    }

    private async Task PaintAsync(int colour)
    {
        if (colour != Colour && Model.Layout.Things.TryGetValue(Thing, out var place))
        {
            Model.Place(Model.Layout.With(Thing, place with { Colour = colour }), $"Colour {Thing} {ThingColours.Names[colour].ToLowerInvariant()}");
            await Changed.InvokeAsync(null);
        }
    }

    private Task<string?> AddColumnAsync(string column) =>
        Unread.FirstOrDefault(each => each.Column == column) is { } found
            ? AddAsync(document => ThingColumns.Add(document, Thing, found), found.Name)
            : Task.FromResult<string?>(null);

    private Task<string?> AddDetailAsync(string name) => name.Length == 0
        ? Task.FromResult<string?>(null)
        : AddAsync(document => OntologyMapEdits.AddDetail(document, Thing, name), name);

    private async Task<string?> AddAsync(Func<OntologyDocument, (OntologyDocument Document, string Detail)> add, string name)
    {
        string? added = null;
        var problem = await EditAsync(
            document =>
            {
                (document, added) = add(document);
                return document;
            },
            $"Add {Thing}'s {name}");

        // It opens, ready to be described; the list it was picked from doesn't draw this part again.
        _detail = added ?? _detail;
        StateHasChanged();
        return problem;
    }

    private async Task ResetAsync()
    {
        var home = Document.HomeOf(Thing);
        if (Model.Reset(OntologyScope.ForThing(Thing)))
        {
            // The guess may have another name for it.
            var now = Model.Document?.Classes.Keys.FirstOrDefault(name => name == Thing || (home is not null && Model.Document.HomeOf(name) is { } other && other.Equals(home.Value)));
            await Changed.InvokeAsync(now is null ? null : OntologySelection.OfThing(now));
        }
    }

    private sealed record Row(string Name, string Column, string Kind, string Marks);
}
