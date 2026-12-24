using NeuRail.Core.Data;

namespace NeuRail.Core.Ontology;

/// <summary>
/// The one rule for a column's label under an ontology (R6.11): the strictest effective label
/// (<see cref="OntologySensitivity.Of"/>) of every detail and link that reads the column, over every thing that is or may be
/// about its table (<see cref="OntologyTableKey.MayBe"/>). In a folder of files a file's name, with and without its ending,
/// and its place are masked together, since each spells the name. A run, a save, Check on data and the browser all ask it. Each
/// label is worked out once, so asking for many columns is cheap.
/// </summary>
public sealed class OntologyColumnLabels
{
    private readonly Dictionary<OntologyTableKey, Dictionary<string, Sensitivity>> _byTable = [];
    private readonly Dictionary<(OntologyTableKey Table, string Column), Sensitivity?> _onAnySheet = [];
    private readonly Lazy<Dictionary<string, Dictionary<string, Sensitivity>>> _bySource;
    private readonly Lazy<IReadOnlyCollection<OntologyColumn>> _columns;
    private readonly Func<OntologyTableKey, IEnumerable<OntologyTableKey>> _same;

    /// <summary>Works out the labels of a document.</summary>
    /// <param name="document">The ontology.</param>
    public OntologyColumnLabels(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var seen = new Dictionary<string, Reading>(StringComparer.Ordinal);
        foreach (var (_, table, details) in Readings(document, seen))
        {
            var labels = In(_byTable, table);
            foreach (var (_, reading) in details)
            {
                Add(labels, reading);
            }
        }

        foreach (var folder in document.Classes.Keys.Where(thing => StoreFolder.IsFolder(document.HomeOf(thing)?.Table)).Select(thing => OntologyTableKey.Of(document, thing)).OfType<OntologyTableKey>().Distinct())
        {
            Spell(_byTable[folder]);
        }

        _bySource = new(() => BySource(document, seen));
        _columns = new(() => ColumnsOf(document, seen));
        _same = OntologyTableKey.Finder(_byTable.Where(pair => pair.Value.Count > 0).Select(pair => pair.Key));
    }

    /// <summary>Every column a detail or a link reads, in the document's order; those of a thing with no table are <see cref="OntologyTableKey.Nowhere"/>.</summary>
    public IReadOnlyCollection<OntologyColumn> Columns => _columns.Value;

    /// <summary>A column's label.</summary>
    /// <param name="table">The table; a workbook with no sheet named may be any of its sheets, so the strictest counts.</param>
    /// <param name="column">The column, case ignored.</param>
    /// <returns>The label, or <see langword="null"/> when no detail reads the column.</returns>
    public Sensitivity? On(OntologyTableKey table, string column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var key = (table, Upper(column));
        if (table.Sheet is not "")
        {
            return Strictest();
        }

        // A blank sheet can be any of hundreds, and hundreds of things can leave it blank, so its answer is remembered.
        return _onAnySheet.TryGetValue(key, out var known) ? known : _onAnySheet[key] = Strictest();

        Sensitivity? Strictest() => _same(table).Max(same => _byTable.TryGetValue(same, out var columns) && columns.TryGetValue(key.Item2, out var label) ? label : (Sensitivity?)null);
    }

    /// <summary>A column's label when only the source is known, as for a query's result: the strictest over its tables.</summary>
    /// <param name="source">The source, as <c>neurail.source</c> names it.</param>
    /// <param name="column">The column, case ignored.</param>
    /// <returns>The label, or <see langword="null"/> when no detail of the source reads such a column.</returns>
    public Sensitivity? OnSource(string source, string column)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(column);
        return _bySource.Value.TryGetValue(OntologyTableKey.SourceOf(source), out var columns) && columns.TryGetValue(Upper(column), out var label) ? label : null;
    }

    // As a read finds a column in the table: by its name, ignoring case.
    private static string Upper(string column) => column.ToUpperInvariant();

    // A file's name is its name without the ending too, and its place spells both, also where only one of them is described.
    private static void Spell(Dictionary<string, Sensitivity> labels)
    {
        var (name, file, link) = (Upper(StoreFolder.Name), Upper(StoreFolder.File), Upper(StoreFolder.Link));
        if (labels.GetValueOrDefault(name) == Sensitivity.Confidential || labels.GetValueOrDefault(file) == Sensitivity.Confidential)
        {
            labels[name] = labels[file] = labels[link] = Sensitivity.Confidential;
        }
    }

    private static void Add(Dictionary<string, Sensitivity> labels, Reading reading) =>
        labels[reading.Key] = labels.TryGetValue(reading.Key, out var known) ? SensitivityHints.Stricter(known, reading.Label) : reading.Label;

    private static Dictionary<string, Sensitivity> In<TKey>(Dictionary<TKey, Dictionary<string, Sensitivity>> all, TKey key)
        where TKey : notnull => all.TryGetValue(key, out var labels) ? labels : all[key] = new(StringComparer.Ordinal);

    // Only a query's result asks for these.
    private static Dictionary<string, Dictionary<string, Sensitivity>> BySource(OntologyDocument document, Dictionary<string, Reading> seen)
    {
        var all = new Dictionary<string, Dictionary<string, Sensitivity>>(StringComparer.Ordinal);
        foreach (var (thing, _, details) in Readings(document, seen))
        {
            if (document.Classes[thing].Annotation(OntologyAnnotations.Source) is { } source)
            {
                var labels = In(all, OntologyTableKey.SourceOf(source));
                foreach (var (_, reading) in details)
                {
                    Add(labels, reading);
                }
            }
        }

        return all;
    }

    // Hundreds of things can inherit the same thousands of details, so what a detail says is worked out once.
    private static IEnumerable<(string Thing, OntologyTableKey Table, IEnumerable<(string Detail, Reading Reading)> Details)> Readings(OntologyDocument document, Dictionary<string, Reading> seen)
    {
        foreach (var thing in document.Classes.Keys)
        {
            yield return (thing, OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing), Of(thing));
        }

        IEnumerable<(string, Reading)> Of(string thing)
        {
            var usage = document.Classes[thing].SlotUsage;
            foreach (var detail in document.SlotNamesOf(thing))
            {
                // What a thing says of a detail itself holds for that thing only.
                if (usage.ContainsKey(detail))
                {
                    yield return (detail, new Reading(detail, document.SlotOf(thing, detail)!));
                }
                else if (seen.TryGetValue(detail, out var known))
                {
                    yield return (detail, known);
                }
                else if (document.Slots.Find(detail) is { } slot)
                {
                    yield return (detail, seen[detail] = new Reading(detail, slot));
                }
            }
        }
    }

    // Who reads each column: only a save and a question ask, so only then.
    private static List<OntologyColumn> ColumnsOf(OntologyDocument document, Dictionary<string, Reading> seen)
    {
        var columns = new Dictionary<(OntologyTableKey Table, string Column), (string Name, List<OntologyColumnDetail> Details)>();
        foreach (var (thing, table, details) in Readings(document, seen))
        {
            foreach (var (detail, reading) in details)
            {
                if (!columns.TryGetValue((table, reading.Key), out var found))
                {
                    columns[(table, reading.Key)] = found = (reading.Column, []);
                }

                found.Details.Add(new OntologyColumnDetail(thing, detail, reading.Label, reading.IsStated, reading.Why));
            }
        }

        return [.. columns.Select(pair => new OntologyColumn(pair.Key.Table, pair.Value.Name, pair.Value.Details.Max(detail => detail.Label), pair.Value.Details))];
    }

    // What a detail says of the column it reads.
    private sealed class Reading(string detail, OntologySlot slot)
    {
        public string Column { get; } = OntologyNames.ColumnOf(detail, slot);

        public string Key { get; } = Upper(OntologyNames.ColumnOf(detail, slot));

        public Sensitivity Label { get; } = OntologySensitivity.Of(detail, slot);

        public bool IsStated { get; } = OntologySensitivity.Label(slot) is not null;

        public string? Why { get; } = slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim() is { Length: > 0 } why ? why : null;
    }
}

/// <summary>A column an ontology reads, with its label (<see cref="OntologyColumnLabels"/>).</summary>
/// <param name="Table">Its table.</param>
/// <param name="Column">Its name, as the first detail writes it.</param>
/// <param name="Label">The strictest label of its details.</param>
/// <param name="Details">The details and links that read it, at least one.</param>
public sealed record OntologyColumn(OntologyTableKey Table, string Column, Sensitivity Label, IReadOnlyList<OntologyColumnDetail> Details);

/// <summary>A detail or link that reads a column.</summary>
/// <param name="Thing">Its thing.</param>
/// <param name="Detail">Its name.</param>
/// <param name="Label">Its own effective label.</param>
/// <param name="IsStated">Whether it states that label; if not, its name suggests it.</param>
/// <param name="Why">The reason its label was lowered for, if one is given.</param>
public sealed record OntologyColumnDetail(string Thing, string Detail, Sensitivity Label, bool IsStated, string? Why);
