using NeuRail.Core.Data;

namespace NeuRail.Core.Ontology;

/// <summary>
/// The one rule for a column's label under an ontology (R6.11): the strictest effective label
/// (<see cref="OntologySensitivity.Of"/>) of every detail and link that reads the column, over every thing that is or may be
/// about its table (<see cref="OntologyTableKey.MayBe"/>). A run, a save, Check on data and the browser all ask it. Each
/// label is worked out once, so asking for many columns is cheap.
/// </summary>
public sealed class OntologyColumnLabels
{
    private readonly Dictionary<(OntologyTableKey Table, string Column), Found> _columns = [];
    private readonly Dictionary<(OntologyTableKey Table, string Column), Sensitivity?> _onAnySheet = [];
    private readonly Dictionary<(string Source, string Column), Sensitivity> _bySource = [];
    private readonly Func<OntologyTableKey, IEnumerable<OntologyTableKey>> _same;

    /// <summary>Works out the labels of a document.</summary>
    /// <param name="document">The ontology.</param>
    public OntologyColumnLabels(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        foreach (var (thing, definition) in document.Classes)
        {
            var table = OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing);
            var source = definition.Annotation(OntologyAnnotations.Source) is { } from ? OntologyTableKey.SourceOf(from) : null;
            foreach (var detail in document.SlotNamesOf(thing))
            {
                if (document.SlotOf(thing, detail) is { } slot)
                {
                    Add(table, source, thing, detail, slot);
                }
            }
        }

        Columns = [.. _columns.Select(pair => new OntologyColumn(pair.Key.Table, pair.Value.Column, pair.Value.Label, pair.Value.Details))];
        _same = OntologyTableKey.Finder(_columns.Keys.Select(key => key.Table));
    }

    /// <summary>Every column a detail or a link reads, in the document's order; those of a thing with no table are <see cref="OntologyTableKey.Nowhere"/>.</summary>
    public IReadOnlyCollection<OntologyColumn> Columns { get; }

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

        Sensitivity? Strictest() => _same(table).Max(same => _columns.TryGetValue((same, key.Item2), out var found) ? found.Label : (Sensitivity?)null);
    }

    /// <summary>A column's label when only the source is known, as for a query's result: the strictest over its tables.</summary>
    /// <param name="source">The source, as <c>neurail.source</c> names it.</param>
    /// <param name="column">The column, case ignored.</param>
    /// <returns>The label, or <see langword="null"/> when no detail of the source reads such a column.</returns>
    public Sensitivity? OnSource(string source, string column)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(column);
        return _bySource.TryGetValue((OntologyTableKey.SourceOf(source), Upper(column)), out var label) ? label : null;
    }

    // As a read finds a column in the table: by its name, ignoring case.
    private static string Upper(string column) => column.ToUpperInvariant();

    private void Add(OntologyTableKey table, string? source, string thing, string detail, OntologySlot slot)
    {
        var column = OntologyNames.ColumnOf(detail, slot);
        var label = OntologySensitivity.Of(detail, slot);
        var why = slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim();
        if (!_columns.TryGetValue((table, Upper(column)), out var found))
        {
            _columns[(table, Upper(column))] = found = new Found(column);
        }

        found.Label = SensitivityHints.Stricter(found.Label, label);
        found.Details.Add(new OntologyColumnDetail(thing, detail, label, OntologySensitivity.Label(slot) is not null, string.IsNullOrEmpty(why) ? null : why));
        if (source is not null)
        {
            var key = (source, Upper(column));
            _bySource[key] = _bySource.TryGetValue(key, out var known) ? SensitivityHints.Stricter(known, label) : label;
        }
    }

    private sealed class Found(string column)
    {
        public string Column { get; } = column;

        public Sensitivity Label { get; set; } = Sensitivity.Public;

        public List<OntologyColumnDetail> Details { get; } = [];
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
