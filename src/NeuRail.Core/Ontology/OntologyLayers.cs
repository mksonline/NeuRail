using NeuRail.Core.Data;
using NeuRail.Core.References;

namespace NeuRail.Core.Ontology;

/// <summary>
/// The layers of a named ontology (R6.12): what people said on a source fills in where the ontology itself is silent. Its
/// own words win. A table or column turned off on its source is a draft here too, and a Confidential tag there counts
/// whatever the ontology says. A run and the browser both ask this one function, so the screen shows what a run does.
/// Nothing is written into the ontology.
/// </summary>
/// <remarks>
/// A tag is found however its table is written (<see cref="OntologyTableKey.MayBe"/>). A lowered tag, a description and
/// other names count only where table and column are written exactly so, of a source with that very name.
/// </remarks>
public static class OntologyLayers
{
    private static readonly char[] Quotes = ['[', ']', '"', '`', ' '];

    /// <summary>Lays what people said on the sources under an ontology.</summary>
    /// <param name="map">The ontology.</param>
    /// <param name="sources">What people said: one thing per table or file, one detail per column.</param>
    /// <returns>The ontology as it is used; <paramref name="map"/> itself when nothing applies.</returns>
    public static OntologyDocument Over(OntologyDocument map, OntologyDocument sources)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(sources);
        var said = sources.Classes.Keys.Select(name => Said.Of(sources, name)).OfType<Said>().ToLookup(each => (each.Key.Source, each.Key.Table));
        if (said.Count == 0)
        {
            return map;
        }

        var classes = map.Classes;
        foreach (var (name, thing) in map.Classes)
        {
            if (map.HomeOf(name) is not { } home)
            {
                continue;
            }

            var key = OntologyTableKey.Of(home.Source, home.Table);
            var about = said[(key.Source, key.Table)].Where(each => each.Key.MayBe(key)).ToList();
            var laid = about.Count == 0 ? thing : Laid(map, name, thing, home, about);
            classes = ReferenceEquals(laid, thing) ? classes : classes.SetItem(name, laid);
        }

        return ReferenceEquals(classes, map.Classes) ? map : map with { Classes = classes };
    }

    private static OntologyClass Laid(OntologyDocument map, string name, OntologyClass thing, OntologyHome home, List<Said> about)
    {
        var exact = about.Find(each => string.Equals(each.Home.Source, home.Source, StringComparison.OrdinalIgnoreCase) && each.Home.Table == home.Table);
        var same = about.FindAll(each => MayBeOneTable(each.Home, home));
        var laid = thing;
        // What a table holds isn't what one value of its column is.
        if (exact is not null && home.Column is null)
        {
            laid = laid with
            {
                Description = Words(laid.Description, exact.Thing.Description),
                Aliases = laid.Aliases.Count > 0 ? laid.Aliases : exact.Thing.Aliases,
            };
        }

        var isOff = same.Exists(each => !each.Thing.IsConfirmed) || (home.Column is { } made && same.Exists(each => each.IsOff(made)));
        if (isOff && laid.IsConfirmed)
        {
            laid = laid.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft);
        }

        var usage = laid.SlotUsage;
        foreach (var detail in map.SlotNamesOf(name))
        {
            if (map.SlotOf(name, detail) is not { } slot)
            {
                continue;
            }

            var column = OntologyNames.ColumnOf(detail, slot);
            var own = usage.Find(detail) ?? new OntologySlot();
            var now = Labelled(own, slot, column, exact, about);
            now = map.IsLink(slot) ? now : Described(now, slot, exact?.Exactly(column));
            if (same.Exists(each => each.IsOff(column)) && OntologyAnnotations.IsConfirmed(slot.Annotation(OntologyAnnotations.Status), true))
            {
                now = now.WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft);
            }

            usage = now.Equals(own) ? usage : usage.SetItem(detail, now);
        }

        laid = ReferenceEquals(usage, laid.SlotUsage) ? laid : laid with { SlotUsage = usage };
        return laid.Equals(thing) ? thing : laid;
    }

    private static OntologySlot Labelled(OntologySlot own, OntologySlot slot, string column, Said? exact, List<Said> about)
    {
        if (about.Exists(each => each.IsConfidential(column)))
        {
            return OntologySensitivity.Label(slot) == Sensitivity.Confidential ? own : own.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential");
        }

        // Also a label NeuRail doesn't know is something the ontology says.
        if (slot.Annotations.ContainsKey(OntologyAnnotations.Sensitivity)
            || exact?.Exactly(column) is not { } said
            || OntologySensitivity.Label(said) is not { } label
            || said.Annotations.Find(OntologyAnnotations.SensitivityOverride) is not { } why)
        {
            return own;
        }

        return own with
        {
            Annotations = own.Annotations
                .SetItem(OntologyAnnotations.Sensitivity, OntologyValue.Of(label.ToString().ToLowerInvariant()))
                .SetItem(OntologyAnnotations.SensitivityOverride, why),
        };
    }

    private static OntologySlot Described(OntologySlot own, OntologySlot slot, OntologySlot? said) => said is null ? own : own with
    {
        Description = string.IsNullOrWhiteSpace(slot.Description) ? Words(own.Description, said.Description) : own.Description,
        Aliases = slot.Aliases.Count > 0 ? own.Aliases : said.Aliases,
    };

    private static string? Words(string? own, string? said) => string.IsNullOrWhiteSpace(own) && !string.IsNullOrWhiteSpace(said) ? said : own;

    // hr.pay isn't sales.pay, but pay may be either. A file has no schema: its key already says that it is the same.
    private static bool MayBeOneTable(OntologyHome a, OntologyHome b)
    {
        if (ReferenceSyntax.Store.HasReferences(a.Source))
        {
            return true;
        }

        var (parts, others) = (Parts(a.Table), Parts(b.Table));
        return parts.Zip(others).All(pair => pair.First == pair.Second);
    }

    // From the table's own name outward: pay, hr, database.
    private static IEnumerable<string> Parts(string table) => table.Split('.').Reverse().Select(part => OntologyTableKey.Fold(part.Trim(Quotes)));

    /// <summary>What people said about one table or file.</summary>
    private sealed class Said
    {
        private readonly HashSet<string> _off = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _confidential = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, OntologySlot> _columns = new(StringComparer.Ordinal);

        private Said(OntologyClass thing, OntologyHome home)
        {
            (Thing, Home, Key) = (thing, home, OntologyTableKey.Of(home.Source, home.Table));
        }

        public OntologyClass Thing { get; }

        public OntologyHome Home { get; }

        public OntologyTableKey Key { get; }

        public static Said? Of(OntologyDocument sources, string name)
        {
            if (sources.HomeOf(name) is not { } home)
            {
                return null;
            }

            var said = new Said(sources.Classes[name], home);
            foreach (var (detail, slot) in sources.SlotNamesOf(name).Select(detail => (detail, Slot: sources.SlotOf(name, detail))).Where(each => each.Slot is not null))
            {
                said.Add(OntologyNames.ColumnOf(detail, slot!), slot!);
            }

            return said;
        }

        public bool IsOff(string column) => _off.Contains(column);

        public bool IsConfidential(string column) => _confidential.Contains(column);

        public OntologySlot? Exactly(string column) => _columns.GetValueOrDefault(column);

        private void Add(string column, OntologySlot slot)
        {
            _columns.TryAdd(column, slot);
            if (!OntologyAnnotations.IsConfirmed(slot.Annotation(OntologyAnnotations.Status), true))
            {
                _off.Add(column);
            }

            if (OntologySensitivity.Label(slot) == Sensitivity.Confidential)
            {
                _confidential.Add(column);
            }
        }
    }
}
