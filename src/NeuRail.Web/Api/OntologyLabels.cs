using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;

namespace NeuRail.Web.Api;

/// <summary>
/// The sensitivity labels of an ontology's details by the column each reads (source, table, column), so a save can name
/// what it lowered and Peek masks by the saved label. Columns are matched by source, table and column and by name, so
/// renaming a detail or its thing, or adding a thing that isn't saved yet, doesn't hide a label.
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
        var old = Saved.Of(before);
        var lowered = new List<(string Change, string? Why)>();
        foreach (var (key, now) in Effective(after))
        {
            if (old.Label(key, now.Name) is { } earlier && now.Label < earlier)
            {
                lowered.Add(($"{now.Name} {Lower(earlier)} → {Lower(now.Label)}", now.Why));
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
        SavedLabels(Saved.Of(saved), sent, thing);

    /// <summary><see cref="SavedLabels(OntologyDocument, OntologyDocument, string)"/> for many things of one document: each is worked out once.</summary>
    /// <param name="saved">The saved document.</param>
    /// <param name="sent">The editor's document, maybe not saved.</param>
    /// <returns>A thing's saved labels by detail name.</returns>
    public static Func<string, Dictionary<string, Sensitivity>> SavedLabels(OntologyDocument saved, OntologyDocument sent)
    {
        var old = Saved.Of(saved);
        var known = new Dictionary<string, Dictionary<string, Sensitivity>>(StringComparer.Ordinal);
        return thing => known.TryGetValue(thing, out var labels) ? labels : known[thing] = SavedLabels(old, sent, thing);
    }

    private static Dictionary<string, Sensitivity> SavedLabels(Saved old, OntologyDocument sent, string thing)
    {
        var labels = new Dictionary<string, Sensitivity>(StringComparer.Ordinal);
        foreach (var detail in sent.Classes.ContainsKey(thing) ? sent.SlotNamesOf(thing) : [])
        {
            if (sent.SlotOf(thing, detail) is { } slot && old.Label(KeyOf(sent, thing, detail, slot), $"{thing}.{detail}") is { } label)
            {
                labels[detail] = label;
            }
        }

        return labels;
    }

    // Each detail's effective label by (source, table, column), links included (their key column can be lowered too); a
    // thing without a source or table is keyed by its name.
    private static Dictionary<(string Source, string Table, string Column), (Sensitivity Label, string Name, string? Why)> Effective(OntologyDocument document)
    {
        var labels = new Dictionary<(string Source, string Table, string Column), (Sensitivity Label, string Name, string? Why)>();
        foreach (var (thing, _) in document.Classes)
        {
            foreach (var detail in document.SlotNamesOf(thing))
            {
                if (document.SlotOf(thing, detail) is not { } slot)
                {
                    continue;
                }

                var key = KeyOf(document, thing, detail, slot);
                var label = OntologySensitivity.Of(detail, slot);
                var why = slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim();
                // Two details reading one column: the stricter one counts, so neither can lower it alone.
                if (!labels.TryGetValue(key, out var known) || label > known.Label)
                {
                    labels[key] = (label, $"{thing}.{detail}", string.IsNullOrEmpty(why) ? null : why);
                }
            }
        }

        return labels;
    }

    private static (string Source, string Table, string Column) KeyOf(OntologyDocument document, string thing, string detail, OntologySlot slot)
    {
        var definition = document.Classes[thing];
        var source = definition.Annotation(OntologyAnnotations.Source) ?? string.Empty;
        // The table's own name, without a schema or quotes, as reads match it; a store's file by its whole name.
        var table = (definition.Annotation(OntologyAnnotations.Table) is not { Length: > 0 } named ? thing
            : ReferenceSyntax.Store.HasReferences(source) ? named.Trim()
            : named.Split('.')[^1].Trim().Trim('[', ']', '"', '`')).ToUpperInvariant();
        return (source.ToUpperInvariant(), table, (slot.Annotation(OntologyAnnotations.Column) ?? detail).ToUpperInvariant());
    }

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private static OntologySlot Unlabelled(OntologySlot slot) => slot.WithAnnotation(OntologyAnnotations.Sensitivity, null);

    // The saved labels by column and by "Thing.detail", the stricter of the two counting.
    private sealed record Saved(
        Dictionary<(string Source, string Table, string Column), (Sensitivity Label, string Name, string? Why)> ByColumn,
        Dictionary<string, Sensitivity> ByName)
    {
        public static Saved Of(OntologyDocument document)
        {
            var byColumn = Effective(document);
            var byName = byColumn.Values
                .GroupBy(each => each.Name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Max(each => each.Label), StringComparer.Ordinal);
            return new Saved(byColumn, byName);
        }

        public Sensitivity? Label((string Source, string Table, string Column) key, string name)
        {
            Sensitivity? label = ByColumn.TryGetValue(key, out var same) ? same.Label : null;
            return ByName.TryGetValue(name, out var named) && (label is null || named > label) ? named : label;
        }
    }
}
