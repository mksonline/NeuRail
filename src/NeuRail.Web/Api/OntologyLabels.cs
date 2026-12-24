using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Descriptions;

namespace NeuRail.Web.Api;

/// <summary>
/// The sensitivity labels of an ontology's details by the column each reads (source, table, column), so a save can name
/// what it lowered and Peek masks by the saved label. Columns are matched by table (<see cref="OntologyTableKey"/>) and
/// column and by name, so renaming a detail or its thing, writing its file another way, or adding a thing that isn't
/// saved yet, doesn't hide a label.
/// </summary>
internal static class OntologyLabels
{
    /// <summary>The changes that lower a label, as "Thing.detail confidential → internal", with the override's reason.</summary>
    /// <param name="before">The saved document.</param>
    /// <param name="after">The document being saved.</param>
    /// <param name="removed">The Confidential columns earlier saves removed, which count as if they were still there.</param>
    /// <returns>The lowerings, possibly none.</returns>
    public static List<(string Change, string? Why)> Lowered(OntologyDocument before, OntologyDocument after, IReadOnlyList<RemovedLabel>? removed = null)
    {
        // A detail is compared with what read the same column before, and with the detail of the same name, whichever was
        // stricter: changing the table, the column or the name in the same save can't hide a lowering.
        // Both sides are looked up alike, so a workbook whose sheet isn't named, which may be any, lowers nothing by itself.
        var (old, now) = (new Labels(before, removed), new Labels(after));
        var lowered = new List<(string Change, string? Why)>();
        // A file's place was hidden for the name it spells, so the reason to show the name is the place's too.
        var names = now.Columns.Where(column => column.Details.Any(each => after.IsFile(each.Thing)) && IsFileName(column.Column))
            .SelectMany(column => column.Details, (column, each) => (column.Table, each.Why)).Where(each => each.Why is not null).ToLookup(each => each.Table, each => each.Why);
        foreach (var column in now.Columns)
        {
            // Looked up once per column: hundreds of thousands of details can read one.
            var label = now.On(column.Table, column.Column)!.Value;
            var earlier = old.On(column.Table, column.Column);
            var strictest = column.Details.First(each => each.Label == column.Label);
            // A column that is lowered is said once, by its strictest detail; a detail that was stricter elsewhere, by its name.
            lowered.AddRange(column.Details.Select(each => (Detail: each, Name: NameOf(each), Stricter: old.Stricter(earlier, NameOf(each))))
                .Where(each => label < each.Stricter && (each.Name == NameOf(strictest) || earlier is null || each.Stricter > earlier))
                .Select(each => ($"{each.Name} {Lower(each.Stricter!.Value)} → {Lower(label)}", each.Detail.Why ?? (after.IsFile(each.Detail.Thing) ? names[column.Table].FirstOrDefault() : null))));
        }

        return lowered;
    }

    /// <summary>The Confidential columns to remember after a save: those it removes, and those removed before that didn't come back.</summary>
    /// <param name="known">Those remembered so far.</param>
    /// <param name="before">The saved document; <see langword="null"/> when there is none that reads.</param>
    /// <param name="after">The document being saved.</param>
    /// <returns>The columns, newest first.</returns>
    public static IEnumerable<RemovedLabel> Removed(IReadOnlyList<RemovedLabel> known, OntologyDocument? before, OntologyDocument after)
    {
        var now = new Labels(after);
        var gone = before is null ? []
            : new OntologyColumnLabels(before).Columns.Where(column => column.Label == Sensitivity.Confidential)
                .SelectMany(column => column.Details.Where(detail => detail.Label == Sensitivity.Confidential).SelectMany(detail => Spelled(before, RemovedLabel.Of(before, column, detail), detail.Thing)));
        return gone.Concat(known)
            .Where(each => now.On(each.Home, each.Column) is null)
            .Select(each => each.Name is { } name && now.Stricter(null, name) is not null ? each with { Name = null } : each)
            .Distinct();
    }

    /// <summary>A document with the labels of removed details back on the columns it reads.</summary>
    /// <param name="document">The document.</param>
    /// <param name="removed">The Confidential columns earlier saves removed.</param>
    /// <returns>The document; the same one when it reads none of them.</returns>
    public static OntologyDocument PutBack(OntologyDocument document, IReadOnlyList<RemovedLabel> removed)
    {
        if (removed.Count == 0)
        {
            return document;
        }

        var old = new Labels(OntologyDocument.Empty, removed);
        return document with
        {
            Classes = new(document.Classes.Select(pair =>
            {
                var usage = pair.Value.SlotUsage;
                foreach (var detail in SavedLabels(old, document, pair.Key).Keys)
                {
                    usage = usage.SetItem(detail, (usage.Find(detail) ?? new OntologySlot()).WithAnnotation(OntologyAnnotations.Sensitivity, "confidential"));
                }

                return KeyValuePair.Create(pair.Key, pair.Value with { SlotUsage = usage });
            })),
        };
    }

    /// <summary>
    /// The labels a new document (created or imported) sets below what the details would have without a label (what their
    /// names suggest), as <see cref="Lowered"/> words them: its overrides, audited like a lowering in a save.
    /// </summary>
    /// <param name="document">The new document.</param>
    /// <returns>The lowerings, possibly none.</returns>
    public static List<(string Change, string? Why)> Overrides(OntologyDocument document)
    {
        var unlabelled = document with
        {
            Slots = new(document.Slots.Select(pair => KeyValuePair.Create(pair.Key, Unlabelled(pair.Value)))),
            Classes = new(document.Classes.Select(pair => KeyValuePair.Create(pair.Key, pair.Value with
            {
                SlotUsage = new(pair.Value.SlotUsage.Select(usage => KeyValuePair.Create(usage.Key, Unlabelled(usage.Value)))),
            }))),
        };
        return Lowered(unlabelled, document);
    }

    /// <summary>
    /// The labels a document newly states below Confidential for columns whose values looked personal (R7.14), as
    /// <see cref="Lowered"/> words them. What the saved document already stated isn't asked again.
    /// </summary>
    /// <param name="before">The saved document; <see langword="null"/> for a new one.</param>
    /// <param name="after">The document being saved.</param>
    /// <param name="personal">The columns whose values looked personal.</param>
    /// <returns>The lowerings, possibly none.</returns>
    public static List<(string Change, string? Why)> Personal(OntologyDocument? before, OntologyDocument after, PersonalColumns personal)
    {
        var stated = before is null ? [] : StatedLow(before).Select(column => (column.Table, column.Column.ToUpperInvariant())).ToHashSet();
        return [.. PersonalAndLow(after, personal)
            .Where(column => !stated.Contains((column.Table, column.Column.ToUpperInvariant())))
            .Select(column => (Detail: Unexplained(column), column.Label))
            .Select(each => ($"{NameOf(each.Detail)} confidential → {Lower(each.Label)}, though its values looked personal", each.Detail.Why))];
    }

    /// <summary>All lowerings of a save, each detail once: what its values say is the fuller reason to ask.</summary>
    /// <param name="lowered">What <see cref="Lowered"/> or <see cref="Overrides"/> found.</param>
    /// <param name="personal">What <see cref="Personal"/> found.</param>
    /// <returns>Both.</returns>
    public static List<(string Change, string? Why)> Together(List<(string Change, string? Why)> lowered, List<(string Change, string? Why)> personal)
    {
        var said = personal.Select(each => Detail(each.Change)).ToHashSet(StringComparer.Ordinal);
        return [.. lowered.Where(each => !said.Contains(Detail(each.Change))), .. personal];

        // "Thing.detail confidential → internal": names may hold spaces, the labels don't.
        static string Detail(string change) => change[..change[..change.LastIndexOf(" → ", StringComparison.Ordinal)].LastIndexOf(' ')];
    }

    /// <summary>The warnings for columns whose values looked personal and that a document states lower with no override (FCH7601).</summary>
    /// <param name="document">The document.</param>
    /// <param name="personal">The columns whose values looked personal.</param>
    /// <returns>One warning per column, on its first detail that states a label.</returns>
    public static IEnumerable<ValidationIssue> Warnings(OntologyDocument document, PersonalColumns personal) => PersonalAndLow(document, personal)
        .Select(column => (column.Label, Detail: Unexplained(column)))
        .Where(each => each.Detail.Why is null)
        .Select(each => ValidationIssue.Warning(
            IssueCodes.SensitivityLowered,
            $"{NameOf(each.Detail)} is labelled {Lower(each.Label)}, but its values looked personal in an earlier read.",
            "Mark it Confidential, or say why it may be shown: untick Confidential on the detail in the graph, which asks.")
            .AtPath(document.Classes[each.Detail.Thing].SlotUsage.Find(each.Detail.Detail)?.Annotations.ContainsKey(OntologyAnnotations.Sensitivity) == true
                ? $"classes.{each.Detail.Thing}.slot_usage.{each.Detail.Detail}.annotations.{OntologyAnnotations.Sensitivity}"
                : $"slots.{each.Detail.Detail}.annotations.{OntologyAnnotations.Sensitivity}"));

    private static IEnumerable<OntologyColumn> PersonalAndLow(OntologyDocument document, PersonalColumns personal) =>
        StatedLow(document).Where(column => personal.Has(column.Table, column.Column, column.Details.Any(each => document.IsFile(each.Thing))));

    // Each detail that states a label needs a reason of its own: another's doesn't speak for it.
    private static OntologyColumnDetail Unexplained(OntologyColumn column) =>
        column.Details.FirstOrDefault(each => each.IsStated && each.Why is null) ?? column.Details.First(each => each.IsStated);

    // A column nothing is stated of keeps the tag its values gave it, so only a stated label shows it.
    private static IEnumerable<OntologyColumn> StatedLow(OntologyDocument document) =>
        new OntologyColumnLabels(document).Columns.Where(column => column.Label < Sensitivity.Confidential && column.Details.Any(each => each.IsStated));

    /// <summary>
    /// The labels the saved document gives the columns a thing's details read in the sent document, or the details of the
    /// same name; a detail reading a column new to the ontology isn't listed.
    /// </summary>
    /// <param name="saved">The saved document.</param>
    /// <param name="sent">The editor's document, maybe not saved.</param>
    /// <param name="thing">The thing in the sent document, maybe not saved.</param>
    /// <param name="removed">The Confidential columns earlier saves removed.</param>
    /// <returns>The saved labels by detail name.</returns>
    public static Dictionary<string, Sensitivity> SavedLabels(OntologyDocument saved, OntologyDocument sent, string thing, IReadOnlyList<RemovedLabel>? removed = null) =>
        SavedLabels(new Labels(saved, removed), sent, thing);

    /// <summary><see cref="SavedLabels(OntologyDocument, OntologyDocument, string, IReadOnlyList{RemovedLabel})"/> for many things of one document: each is worked out once.</summary>
    /// <param name="saved">The saved document.</param>
    /// <param name="sent">The editor's document, maybe not saved.</param>
    /// <param name="removed">The Confidential columns earlier saves removed.</param>
    /// <returns>A thing's saved labels by detail name.</returns>
    public static Func<string, Dictionary<string, Sensitivity>> SavedLabels(OntologyDocument saved, OntologyDocument sent, IReadOnlyList<RemovedLabel>? removed)
    {
        var old = new Labels(saved, removed);
        var known = new Dictionary<string, Dictionary<string, Sensitivity>>(StringComparer.Ordinal);
        return thing => known.TryGetValue(thing, out var labels) ? labels : known[thing] = SavedLabels(old, sent, thing);
    }

    private static Dictionary<string, Sensitivity> SavedLabels(Labels old, OntologyDocument sent, string thing)
    {
        var labels = new Dictionary<string, Sensitivity>(StringComparer.Ordinal);
        var table = TableOf(sent, thing);
        foreach (var detail in sent.Classes.ContainsKey(thing) ? sent.SlotNamesOf(thing) : [])
        {
            if (sent.SlotOf(thing, detail) is { } slot && old.Stricter(old.On(table, OntologyNames.ColumnOf(detail, slot)), $"{thing}.{detail}") is { } label)
            {
                labels[detail] = label;
            }
        }

        return labels;
    }

    // Only a thing with a source and a table is read; any other is known by its name alone, so it can't stand in for a table.
    private static OntologyTableKey TableOf(OntologyDocument document, string thing) =>
        OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing);

    // A file's name that was hidden is remembered for its place as well, which spells it.
    private static IEnumerable<RemovedLabel> Spelled(OntologyDocument document, RemovedLabel label, string thing) =>
        document.IsFile(thing) && IsFileName(label.Column)
            ? new[] { StoreFolder.Name, StoreFolder.File, StoreFolder.Link }.Where(column => !string.Equals(column, label.Column, StringComparison.OrdinalIgnoreCase)).Select(column => label with { Column = column, Name = null }).Prepend(label)
            : [label];

    private static bool IsFile(this OntologyDocument document, string thing) => StoreFolder.IsFolder(document.HomeOf(thing)?.Table);

    private static bool IsFileName(string column) => string.Equals(column, StoreFolder.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(column, StoreFolder.File, StringComparison.OrdinalIgnoreCase);

    // Names may hold dots, so two details can have one full name: the stricter label counts there too.
    private static string NameOf(OntologyColumnDetail detail) => $"{detail.Thing}.{detail.Detail}";

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private static OntologySlot Unlabelled(OntologySlot slot) => slot.WithAnnotation(OntologyAnnotations.Sensitivity, null);

    // A document's effective labels by column, links included (their key column can be lowered too), and by "Thing.detail".
    private sealed class Labels
    {
        private readonly OntologyColumnLabels _byColumn;
        private readonly Dictionary<string, Sensitivity> _byName = new(StringComparer.Ordinal);
        private readonly HashSet<(OntologyTableKey Table, string Column)> _removed;
        private readonly Func<OntologyTableKey, IEnumerable<OntologyTableKey>> _removedFrom;

        public Labels(OntologyDocument document, IReadOnlyList<RemovedLabel>? removed = null)
        {
            _byColumn = new OntologyColumnLabels(document);
            _removed = [.. (removed ?? []).Select(each => (each.Home, each.Column.ToUpperInvariant()))];
            _removedFrom = OntologyTableKey.Finder(_removed.Select(each => each.Table));
            foreach (var each in (removed ?? []).Where(each => each.Name is not null))
            {
                _byName[each.Name!] = Sensitivity.Confidential;
            }

            foreach (var detail in _byColumn.Columns.SelectMany(column => column.Details))
            {
                var name = NameOf(detail);
                _byName[name] = _byName.TryGetValue(name, out var known) ? SensitivityHints.Stricter(known, detail.Label) : detail.Label;
            }
        }

        public IReadOnlyCollection<OntologyColumn> Columns => _byColumn.Columns;

        public Sensitivity? On(OntologyTableKey table, string column) =>
            _removed.Count > 0 && _removedFrom(table).Any(same => _removed.Contains((same, column.ToUpperInvariant()))) ? Sensitivity.Confidential : _byColumn.On(table, column);

        // The stricter of a column's label and the one the detail of this name had, wherever it read.
        public Sensitivity? Stricter(Sensitivity? label, string name) =>
            _byName.TryGetValue(name, out var named) && (label is null || named > label) ? named : label;
    }
}
