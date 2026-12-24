using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>What can be said about one detail of a thing. A detail other things have too changes for this thing only.</summary>
public sealed partial class DetailSettings
{
    private bool _lowering;
    private string _reason = string.Empty;

    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>The thing.</summary>
    [Parameter]
    [EditorRequired]
    public string Thing { get; set; } = default!;

    /// <summary>The detail.</summary>
    [Parameter]
    [EditorRequired]
    public string Detail { get; set; } = default!;

    /// <summary>Raised when the detail got another name, or <see langword="null"/> when it is gone.</summary>
    [Parameter]
    public EventCallback<string?> DetailChanged { get; set; }

    private OntologySlot Slot => Document.SlotOf(Thing, Detail)!;

    private bool IsFromColumn => Document.ValuesOf(Thing) is not null;

    private string Column => OntologyNames.ColumnOf(Detail, Slot);

    private IReadOnlyList<ThingColumn> Columns => ThingColumns.Unread(Document, Model.Suggested, Thing);

    // Only what is known of a source says this: NeuRail just looked at its columns.
    private bool IsGone => Model.IsSource && ThingColumns.Of(Document, Model.Suggested, Thing).All(each => each.Column != Column);

    private string UsableLabel => Model.IsSource ? "It may be used" : "Chat may use it";

    private string WhyShown => Model.IsSource
        ? "Why may it be shown? Every Data Table here with no ontology named shows it from now on wherever it is read as it is, for later rows too, and also if the source changes. An ontology that says nothing about this column shows it too, in Chat and in joined tables. The change is audited."
        : "Why may it be shown? The change is audited, and Check keeps warning about it (FCH7601).";

    private string Kind => OntologyKinds.Of(Document, Slot);

    // As a run uses it: with what people said on its source.
    private OntologyDocument Used => Model.Effective ?? Document;

    private OntologySlot Counts => Used.SlotOf(Thing, Detail) ?? Slot;

    private IReadOnlyList<string> Said => SourceSays.Of(Document, Used, Thing, Detail);

    // What only the source can change: turning the column on, and showing what it calls Confidential.
    private bool IsOffThere => SourceSays.IsOff(Document, Used, Thing, Detail);

    private bool IsHiddenThere => OntologySensitivity.Label(Counts) == Sensitivity.Confidential && OntologySensitivity.Label(Slot) != Sensitivity.Confidential;

    private bool IsUsable => !string.Equals(Counts.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);

    private bool IsConfidential => ThingLook.IsConfidential(Detail, Counts);

    private IReadOnlyList<string> Values => Slot.Range is { } range && Document.Enums.Find(range) is { } list ? [.. list.PermissibleValues.Keys] : [];

    private bool HasRules => Values.Count > 0 || Slot.Pattern is not null;

    private string? WhyNotAThing => OntologyMapEdits.WhyNotAThing(Document, Thing, Detail);

    private IReadOnlyList<string> AlsoIn => [.. Document.Classes.Where(pair => pair.Key != Thing && pair.Value.Slots.Contains(Detail, StringComparer.Ordinal)).Select(pair => pair.Key)];

    // An edit of this detail; it may give this thing a copy under another name, which the panel then follows.
    private async Task<string?> SetAsync(Func<OntologyDocument, OntologyDocument> edit, string what)
    {
        var (thing, detail) = (Thing, Detail);
        string? now = detail;
        var problem = await EditAsync(
            document =>
            {
                var after = edit(document);
                now = OntologyMapEdits.Follow(document, after, thing, detail);
                return after;
            },
            what);
        if (problem is null && now != detail)
        {
            await DetailChanged.InvokeAsync(now);
        }

        return problem;
    }

    // A tick that wasn't taken says why under the boxes; the box itself has no room for it.
    private async Task<bool> TickAsync(Func<OntologyDocument, OntologyDocument> edit, string what)
    {
        var made = await SetAsync(edit, what) is null;
        StateHasChanged();
        return made;
    }

    private async Task<string?> RenameAsync(string name)
    {
        string? now = null;
        var problem = await EditAsync(
            document =>
            {
                (document, now) = OntologyMapEdits.RenameSlot(document, Thing, Detail, name);
                return document;
            },
            $"Rename {Thing}'s {Detail} to {OntologyMapEdits.NameFrom(name)}");
        if (now is not null && now != Detail)
        {
            await DetailChanged.InvokeAsync(now);
        }

        return problem;
    }

    private Task<string?> ReadAsync(string column) => SetAsync(
        document => ThingColumns.Read(document, Thing, Detail, Columns.FirstOrDefault(each => each.Column == column) ?? new ThingColumn(column, column.Length == 0 ? Detail : column, null, false)),
        $"Read {Thing}'s {Detail} from {(column.Length == 0 ? Detail : column)}");

    private Task<string?> SetKindAsync(string range) => SetAsync(
        document => OntologyMapEdits.SetSlot(document, Thing, Detail, slot => slot with { Range = range == (document.DefaultRange ?? "string") ? null : range }), $"Make {Thing}'s {Detail} {OntologyKinds.Words(range).ToLowerInvariant()}");

    private Task<string?> NameAlsoAsync(string names) => SetAsync(
        document => OntologyMapEdits.SetSlot(document, Thing, Detail, slot => slot with { Aliases = OntologyMapEdits.Words(names.Split(',')) }), $"Change what {Thing}'s {Detail} is also called");

    private Task<string?> DescribeAsync(string text) => SetAsync(
        document => OntologyMapEdits.SetSlot(document, Thing, Detail, slot => slot with { Description = text.Length == 0 ? null : text }), $"Describe {Thing}'s {Detail}");

    private Task<bool> SetIdAsync(bool on) => TickAsync(
        document => OntologyMapEdits.SetIdentifier(document, Thing, on ? Detail : null), on ? $"Make {Detail} the ID of {Thing}" : $"Take the ID off {Thing}'s {Detail}");

    private Task<bool> SetRequiredAsync(bool on) => TickAsync(
        document => OntologyMapEdits.SetSlot(document, Thing, Detail, slot => slot with { Required = on ? true : null }), on ? $"Require {Thing}'s {Detail}" : $"Let {Thing}'s {Detail} be empty");

    private Task<bool> SetUsableAsync(bool on) => TickAsync(
        document => OntologyMapEdits.SetUsable(document, Thing, Detail, on), on ? $"Let Chat use {Thing}'s {Detail}" : $"Keep {Thing}'s {Detail} from Chat");

    private Task<bool> SetConfidentialAsync(bool on)
    {
        if (on)
        {
            return TickAsync(document => OntologyMapEdits.MarkConfidential(document, Thing, Detail), $"Mark {Thing}'s {Detail} confidential");
        }

        // Lowering it asks why first (spec §5.5b); until then the box stays ticked.
        (_lowering, _reason) = (true, string.Empty);
        StateHasChanged();
        return Task.FromResult(false);
    }

    private async Task ReasonKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            await LowerAsync();
        }
        else if (args.Key == "Escape")
        {
            _lowering = false;
        }
    }

    private async Task LowerAsync()
    {
        if (string.IsNullOrWhiteSpace(_reason))
        {
            return;
        }

        var reason = _reason;
        _lowering = false;
        await SetAsync(document => OntologyMapEdits.LowerSensitivity(document, Thing, Detail, reason), $"Lower {Thing}'s {Detail} to Internal");
    }

    private Task<string?> SetValuesAsync(string values) => SetAsync(
        document => OntologyMapEdits.SetAllowedValues(document, Thing, Detail, values.Split(',')), $"Change the values {Thing}'s {Detail} may have");

    private Task<string?> SetPatternAsync(string pattern) => SetAsync(
        document => OntologyMapEdits.SetSlot(document, Thing, Detail, slot => slot with { Pattern = pattern.Length == 0 ? null : pattern }), $"Change what {Thing}'s {Detail} looks like");

    private Task MakeThingAsync() => MakeThingAsync(Thing, Detail);

    private async Task RemoveDetailAsync()
    {
        if (await EditAsync(document => OntologyMapEdits.RemoveDetail(document, Thing, Detail), $"Remove {Thing}'s {Detail}") is null)
        {
            SayWithUndo($"Removed {Thing}'s {Detail}. Its column isn't touched.", OntologySelection.OfThing(Thing));
            await DetailChanged.InvokeAsync(null);
        }
    }
}
