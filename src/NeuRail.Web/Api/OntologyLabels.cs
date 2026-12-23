using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Ontologies;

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
        foreach (var (key, column) in now.ByColumn)
        {
            // Looked up once per column: hundreds of thousands of details can read one.
            var label = now.On(key)!.Value;
            var earlier = old.On(key);
            // A column that is lowered is said once, by its strictest detail; a detail that was stricter elsewhere, by its name.
            foreach (var each in column.Details)
            {
                if (old.Stricter(earlier, each.Name) is { } stricter && label < stricter && (each.Name == column.Strictest.Name || earlier is null || stricter > earlier))
                {
                    lowered.Add(($"{each.Name} {Lower(stricter)} → {Lower(label)}", each.Why));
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
            if (sent.SlotOf(thing, detail) is { } slot && old.Stricter(old.On((table, ColumnOf(detail, slot))), $"{thing}.{detail}") is { } label)
            {
                labels[detail] = label;
            }
        }

        return labels;
    }

    // Only a thing with a source and a table is read; any other is known by its name alone, so it can't stand in for a table.
    private static OntologyTableKey TableOf(OntologyDocument document, string thing) =>
        OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing);

    // As a read finds a column in the table: by its name, ignoring case.
    private static string ColumnOf(string detail, OntologySlot slot) => (slot.Annotation(OntologyAnnotations.Column) ?? detail).ToUpperInvariant();

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private static OntologySlot Unlabelled(OntologySlot slot) => slot.WithAnnotation(OntologyAnnotations.Sensitivity, null);

    // A document's effective labels by column, links included (their key column can be lowered too), and by "Thing.detail".
    private sealed class Labels
    {
        private readonly Dictionary<string, Sensitivity> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<(OntologyTableKey Table, string Column), Sensitivity?> _onAnySheet = [];
        private readonly Func<OntologyTableKey, IEnumerable<OntologyTableKey>> _same;

        public Labels(OntologyDocument document)
        {
            foreach (var (thing, _) in document.Classes)
            {
                var table = TableOf(document, thing);
                foreach (var detail in document.SlotNamesOf(thing))
                {
                    if (document.SlotOf(thing, detail) is not { } slot)
                    {
                        continue;
                    }

                    var label = OntologySensitivity.Of(detail, slot);
                    var why = slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim();
                    var key = (table, ColumnOf(detail, slot));
                    if (!ByColumn.TryGetValue(key, out var column))
                    {
                        ByColumn[key] = column = new Column();
                    }

                    // Names may hold dots, so two details can have one full name: the stricter label counts there too.
                    var name = $"{thing}.{detail}";
                    column.Add((label, name, string.IsNullOrEmpty(why) ? null : why));
                    _byName[name] = _byName.TryGetValue(name, out var known) ? SensitivityHints.Stricter(known, label) : label;
                }
            }

            _same = OntologyTableKey.Finder(ByColumn.Keys.Select(key => key.Table));
        }

        public Dictionary<(OntologyTableKey Table, string Column), Column> ByColumn { get; } = [];

        // The strictest label on a column, over every table the key can be. A blank sheet can be any of hundreds, and
        // hundreds of things can leave it blank, so its answer is remembered.
        public Sensitivity? On((OntologyTableKey Table, string Column) key)
        {
            if (key.Table.Sheet is not "")
            {
                return Strictest();
            }

            return _onAnySheet.TryGetValue(key, out var known) ? known : _onAnySheet[key] = Strictest();

            Sensitivity? Strictest() =>
                _same(key.Table).Max(table => ByColumn.TryGetValue((table, key.Column), out var column) ? column.Strictest.Label : (Sensitivity?)null);
        }

        // The stricter of a column's label and the one the detail of this name had, wherever it read.
        public Sensitivity? Stricter(Sensitivity? label, string name) =>
            _byName.TryGetValue(name, out var named) && (label is null || named > label) ? named : label;
    }

    // The details that read one column: the strictest one counts, so none can lower it alone.
    private sealed class Column
    {
        public List<(Sensitivity Label, string Name, string? Why)> Details { get; } = [];

        public (Sensitivity Label, string Name, string? Why) Strictest { get; private set; }

        public void Add((Sensitivity Label, string Name, string? Why) detail)
        {
            Strictest = Details.Count == 0 || detail.Label > Strictest.Label ? detail : Strictest;
            Details.Add(detail);
        }
    }
}
