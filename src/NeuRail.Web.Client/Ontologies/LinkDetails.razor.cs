using System.Globalization;
using Microsoft.AspNetCore.Components;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The panel's Details of a link.</summary>
public sealed partial class LinkDetails
{
    // The choice that stands for the column the link reads now; no detail can be called this.
    private const string Current = "=";

    private string? _wording;
    private string? _role;
    private string? _note;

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

    /// <summary>Whether it was drawn a moment ago, so its wording takes the caret.</summary>
    [Parameter]
    public bool IsNew { get; set; }

    /// <summary>What the last Check on data found.</summary>
    [Parameter]
    public OntologySampleReport? Report { get; set; }

    /// <summary>Checks the ontology on data; it gives <see langword="null"/> when that failed.</summary>
    [Parameter]
    public Func<Task<OntologySampleReport?>>? Check { get; set; }

    /// <summary>Whether a check is running.</summary>
    [Parameter]
    public bool Checking { get; set; }

    /// <summary>Why the last check failed.</summary>
    [Parameter]
    public string? CheckProblem { get; set; }

    /// <summary>A thing's colour as a style, for its dot.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, string> DotStyle { get; set; } = default!;

    /// <summary>Raised when someone picks one of its ends.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    private GraphEdge Edge => Graph.Edges.First(edge => edge.Selection == OntologySelection.OfLink(Thing, Link));

    private OntologySlot Slot => Document.SlotOf(Thing, Link)!;

    private bool IsMany => Slot.Multivalued == true;

    private bool IsDraft => string.Equals(Slot.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);

    // With what is being typed in the wording and the far end's name.
    private string Sentence
    {
        get
        {
            var wording = _wording is null ? Edge.Wording : _wording.Trim() is { Length: > 0 } typed ? typed : OntologyGraph.PlainWording(Document, Thing, Edge.Target);
            var role = _role is null ? Edge.Role : _role.Trim() is { Length: > 0 } called ? called : null;
            return OntologyGraph.Sentence(Thing, wording, IsMany ? LinkCardinality.Many : LinkCardinality.One, Edge.Target, role);
        }
    }

    private string StateText
    {
        get
        {
            if (Model.IsSource)
            {
                return IsDraft ? "NeuRail's draft, not confirmed yet." : "Confirmed.";
            }

            if (Edge.State == GraphState.Confirmed)
            {
                return "Confirmed: Chat joins on it.";
            }

            var used = Model.Effective ?? Document;
            if (SourceSays.IsOff(Document, used, Thing, Link))
            {
                return $"{SourceSays.Name(Document, Thing)} turned its column off: Chat ignores it.";
            }

            // The link may be confirmed itself and still wait for a thing that isn't.
            var waits = new[] { Thing, Edge.Target }.Distinct().Where(thing => !used.Classes[thing].IsConfirmed).ToList();
            return IsDraft || waits.Count == 0 ? "A draft: Chat ignores it." : $"Chat ignores it while {string.Join(" and ", waits)} {(waits.Count == 1 ? "is a draft" : "are drafts")}.";
        }
    }

    private string? WhyNot => OntologyMapEdits.WhyNotConfirm(Document, Thing, Link);

    // What can become the target's ID, when that is all that is missing.
    private IReadOnlyList<string> IdChoices => Column is null || Document.HomeOf(Thing) is null || Document.HomeOf(Edge.Target) is null || Key is not null ? []
        : [.. Document.SlotNamesOf(Edge.Target).Where(detail => Document.SlotOf(Edge.Target, detail) is { } slot && !Document.IsLink(slot))];

    private string? Key => Document.IdentifierOf(Edge.Target);

    private bool CanSwap => Thing != Edge.Target && Document.ValuesOf(Edge.Target) is null;

    private string? Column => OntologyMapEdits.MatchColumn(Document, Thing, Link);

    private IReadOnlyList<string> MatchChoices => OntologyMapEdits.MatchChoices(Document, Thing, Edge.Target);

    private OntologyLinkMatch? Measured => Report?.Links.FirstOrDefault(match => match.Thing == Thing && match.Link == Link && match.Checked > 0);

    private double? Ratio => Measured?.Ratio
        ?? (double.TryParse(Slot.Annotation(OntologyAnnotations.Match), NumberStyles.Float, CultureInfo.InvariantCulture, out var saved) ? saved : null);

    private string MatchedOn => Key is { } key
        ? $"{Thing}'s {Column} with the {Edge.Role ?? Edge.Target}'s {OntologyNames.ColumnOf(key, Document.SlotOf(Edge.Target, key)!)}"
        : $"{Thing}'s {Column}. {Edge.Target} has no ID detail to match it with.";

    private bool CanReset => Model.Differs(OntologyScope.Link(Link));

    internal static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(share * 100):0}%");

    private string MatchText(double ratio)
    {
        if (Measured is not { } measured)
        {
            return $"{Percent(ratio)} matched when it was last measured.";
        }

        var empty = measured.Empty == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" {measured.Empty} {(measured.Empty == 1 ? "has" : "have")} no value.");
        return string.Create(CultureInfo.InvariantCulture, $"{Percent(ratio)} match: {measured.Matched} of {measured.Checked} {Thing} rows find their {Edge.Role ?? Edge.Target}.{empty}");
    }

    // An edit that may give this thing a copy of the link under another name; the selection follows it.
    private Task<string?> SetAsync(Func<OntologyDocument, OntologyDocument> edit, string what)
    {
        string? now = Link;
        return EditAsync(
            document =>
            {
                var after = edit(document);
                now = OntologyMapEdits.Follow(document, after, Thing, Link);
                return after;
            },
            what,
            () => now is null || now == Link ? null : OntologySelection.OfLink(Thing, now));
    }

    private Task<string?> SlotAsync(Func<OntologySlot, OntologySlot> change, string what) => SetAsync(document => OntologyMapEdits.SetSlot(document, Thing, Link, change), what);

    private Task<string?> WordAsync(string wording) => SlotAsync(slot => slot with { Title = wording.Length == 0 ? null : wording }, $"Word {Thing}'s link to {Edge.Target}");

    private Task<string?> SetManyAsync(string many) => SlotAsync(slot => slot with { Multivalued = many == "many" ? true : null }, $"Let {Thing} have {many} {Edge.Target}");

    private async Task<bool> SetRequiredAsync(bool on) =>
        await SlotAsync(slot => slot with { Required = on ? true : null }, on ? $"Require {Thing}'s {Edge.Target}" : $"Let {Thing} have no {Edge.Target}") is null;

    private Task<string?> NameRoleAsync(string role)
    {
        var to = role.Length == 0 ? Edge.Target.ToLowerInvariant() : role;
        string? now = null;
        return EditAsync(
            document =>
            {
                (document, now) = OntologyMapEdits.RenameSlot(document, Thing, Link, to);
                return document;
            },
            $"Call the far end {role}",
            () => OntologySelection.OfLink(Thing, now!));
    }

    private Task<string?> NameAlsoAsync(string names) => SlotAsync(slot => slot with { Aliases = OntologyMapEdits.Words(names.Split(',')) }, $"Change what {Thing}'s link is also called");

    private Task<string?> MatchAsync(string detail) => detail == Current ? Task.FromResult<string?>(null)
        : SetAsync(document => OntologyMapEdits.MatchOn(document, Thing, Link, detail.Length == 0 ? null : detail), $"Match {Thing}'s {Edge.Role ?? Edge.Target} on {(detail.Length == 0 ? "nothing" : detail)}");

    private Task<string?> PickIdAsync(string detail) => detail.Length == 0 ? Task.FromResult<string?>(null)
        : EditAsync(document => OntologyMapEdits.SetIdentifier(document, Edge.Target, detail), $"Make {detail} the ID of {Edge.Target}");

    private Task ConfirmAsync()
    {
        var ratio = Measured?.Ratio;
        return SetAsync(document => OntologyMapEdits.ConfirmLink(document, Thing, Link, ratio), $"Confirm: {Edge.Sentence.TrimEnd('.')}");
    }

    private Task SwapAsync()
    {
        (string Thing, string Link) now = (Thing, Link);
        return EditAsync(
            document =>
            {
                (document, now.Thing, now.Link) = OntologyMapEdits.SwapLink(document, Thing, Link);
                return document;
            },
            $"Turn {Thing}'s link to {Edge.Target} round",
            () => OntologySelection.OfLink(now.Thing, now.Link));
    }

    private Task TurnBackAsync() =>
        EditAsync(document => OntologyMapEdits.RejectLink(document, Thing, Link), $"Turn {Thing}'s {OntologyNames.Words(Link)} back into a plain detail", () => OntologySelection.OfThing(Thing));

    private async Task ResetAsync()
    {
        if (Model.Reset(OntologyScope.Link(Link)))
        {
            await Changed.InvokeAsync(null);
        }
    }

    // What the check found is kept with the link, so it is known after the page closes too.
    private async Task MeasureAsync()
    {
        _note = null;
        if (Check is null || await Check() is not { } report)
        {
            return;
        }

        if (report.Links.FirstOrDefault(match => match.Thing == Thing && match.Link == Link && match.Checked > 0) is { } found)
        {
            await SetAsync(document => OntologyMapEdits.RecordMatch(document, Thing, Link, found.Ratio), $"Keep the {Percent(found.Ratio)} match");
        }
        else
        {
            _note = report.Issues.FirstOrDefault(issue => issue.Path?.StartsWith($"classes.{Thing}", StringComparison.Ordinal) == true)?.Message
                ?? "NeuRail found no values to compare. Pick the detail that holds the match.";
        }
    }
}
