using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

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
    /// <returns>The lowerings, possibly none.</returns>
    public static List<(string Change, string? Why)> Lowered(OntologyDocument before, OntologyDocument after)
    {
        // A detail is compared with what read the same column before, and with the detail of the same name, whichever was
        // stricter: changing the table, the column or the name in the same save can't hide a lowering.
        // Both sides are looked up alike, so a workbook whose sheet isn't named, which may be any, lowers nothing by itself.
        var (old, now) = (new Labels(before), new Labels(after));
        var lowered = new List<(string Change, string? Why)>();
        foreach (var column in now.Columns)
        {
            // Looked up once per column: hundreds of thousands of details can read one.
            var label = now.On(column.Table, column.Column)!.Value;
            var earlier = old.On(column.Table, column.Column);
            var strictest = column.Details.First(each => each.Label == column.Label);
            // A column that is lowered is said once, by its strictest detail; a detail that was stricter elsewhere, by its name.
            foreach (var each in column.Details)
            {
                if (old.Stricter(earlier, NameOf(each)) is { } stricter && label < stricter && (NameOf(each) == NameOf(strictest) || earlier is null || stricter > earlier))
                {
                    lowered.Add(($"{NameOf(each)} {Lower(stricter)} → {Lower(label)}", each.Why));
                }
            }
        }

        return lowered;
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
    /// The labels the saved document gives the columns a thing's details read in the sent document, or the details of the
    /// same name; a detail reading a column new to the ontology isn't listed.
    /// </summary>
    /// <param name="saved">The saved document.</param>
    /// <param name="sent">The editor's document, maybe not saved.</param>
    /// <param name="thing">The thing in the sent document, maybe not saved.</param>
    /// <returns>The saved labels by detail name.</returns>
    public static Dictionary<string, Sensitivity> SavedLabels(OntologyDocument saved, OntologyDocument sent, string thing) =>
        SavedLabels(new Labels(saved), sent, thing);

    /// <summary><see cref="SavedLabels(OntologyDocument, OntologyDocument, string)"/> for many things of one document: each is worked out once.</summary>
    /// <param name="saved">The saved document.</param>
    /// <param name="sent">The editor's document, maybe not saved.</param>
    /// <returns>A thing's saved labels by detail name.</returns>
    public static Func<string, Dictionary<string, Sensitivity>> SavedLabels(OntologyDocument saved, OntologyDocument sent)
    {
        var old = new Labels(saved);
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

    // Names may hold dots, so two details can have one full name: the stricter label counts there too.
    private static string NameOf(OntologyColumnDetail detail) => $"{detail.Thing}.{detail.Detail}";

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private static OntologySlot Unlabelled(OntologySlot slot) => slot.WithAnnotation(OntologyAnnotations.Sensitivity, null);

    // A document's effective labels by column, links included (their key column can be lowered too), and by "Thing.detail".
    private sealed class Labels
    {
        private readonly OntologyColumnLabels _byColumn;
        private readonly Dictionary<string, Sensitivity> _byName = new(StringComparer.Ordinal);

        public Labels(OntologyDocument document)
        {
            _byColumn = new OntologyColumnLabels(document);
            foreach (var detail in _byColumn.Columns.SelectMany(column => column.Details))
            {
                var name = NameOf(detail);
                _byName[name] = _byName.TryGetValue(name, out var known) ? SensitivityHints.Stricter(known, detail.Label) : detail.Label;
            }
        }

        public IReadOnlyCollection<OntologyColumn> Columns => _byColumn.Columns;

        public Sensitivity? On(OntologyTableKey table, string column) => _byColumn.On(table, column);

        // The stricter of a column's label and the one the detail of this name had, wherever it read.
        public Sensitivity? Stricter(Sensitivity? label, string name) =>
            _byName.TryGetValue(name, out var named) && (label is null || named > label) ? named : label;
    }
}
