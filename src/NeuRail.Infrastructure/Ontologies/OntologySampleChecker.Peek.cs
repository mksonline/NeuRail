using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Ontologies;

/// <content>Peek: a few rows of a thing, and the labels its cells and the check's suggestions go by.</content>
internal sealed partial class OntologySampleChecker
{
    /// <inheritdoc />
    public async Task<OntologyPeek> PeekAsync(OntologyDocument document, string thing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(thing);
        var found = document.Classes.Find(thing) ?? throw new WidgetException($"The ontology has no thing named {thing}.", "It may have been renamed or removed. Reload the ontology and pick one of its things.");
        var column = document.ValuesOf(thing);
        var query = Query(found, column is null ? IOntologySampleChecker.PeekRows : IOntologySampleChecker.MaxRows)
            ?? throw new WidgetException($"{thing} doesn't say where it lives yet, so there's nothing to peek at.", "Draft it from a source, or set its source and table.");
        var table = await tables.ReadAsync(query, cancellationToken).ConfigureAwait(false);
        // A thing made from a column shows values that differ, not the first rows that repeat one.
        var rows = column is null ? table.Rows : table.IndexOf(column) is >= 0 and var index ? Distinct(table, index) : [];
        var labels = new OntologyColumnLabels(document);
        return new OntologyPeek(thing, [.. rows.Take(IOntologySampleChecker.PeekRows).Select(row => Cells(document, labels, thing, table, row))]);
    }

    /// <summary>The cells of one row, in the thing's detail order, Confidential ones masked.</summary>
    private static IReadOnlyList<OntologyPeekCell> Cells(OntologyDocument document, OntologyColumnLabels labels, string thing, Table table, IReadOnlyList<object?> row)
    {
        var home = HomeOf(document, thing);
        return
        [
            .. document.SlotNamesOf(thing)
                .Select(detail => (detail, slot: document.SlotOf(thing, detail)!))
                .Where(each => !document.IsLink(each.slot))
                .Select(each => (each.detail, index: table.IndexOf(OntologyNames.ColumnOf(each.detail, each.slot)), each.slot))
                .Where(each => each.index >= 0)
                .Select(each =>
                {
                    var label = LabelOf(labels, home, each.detail, each.slot, table.Columns[each.index]);
                    var value = row[each.index];
                    return new OntologyPeekCell(each.detail, IsEmpty(value) ? null : label == Sensitivity.Confidential ? OntologyPeekCell.Mask : Table.CellText(value), label);
                }),
        ];
    }

    /// <summary>
    /// Whether an unlabelled detail's sample values suggest it is sensitive while it isn't Confidential: at least three values,
    /// and more than half of them look like emails, phone or card numbers, or government ids.
    /// </summary>
    internal static bool SensitivitySuggested(string detail, OntologySlot slot, Table table, int column, PersonalValues personal)
    {
        // A label a user set (or lowered, with FCH7601) is their call: only unlabelled details get the suggestion.
        if (OntologySensitivity.Label(slot) is not null || SensitivityOf(detail, slot, table.Columns[column]) == Sensitivity.Confidential)
        {
            return false;
        }

        return personal.In(table, column);
    }

    /// <summary>Which columns' values look personal, each looked at once per check: hundreds of things can read one table.</summary>
    internal sealed class PersonalValues
    {
        private readonly Dictionary<(Table Table, int Column), bool> _known = [];

        /// <summary>Whether a column's values look like emails, phone or card numbers, or government ids.</summary>
        /// <param name="table">The table.</param>
        /// <param name="column">The column's place in it.</param>
        /// <returns><see langword="true"/> when more than half of them do.</returns>
        public bool In(Table table, int column) =>
            _known.TryGetValue((table, column), out var looks) ? looks
            : _known[(table, column)] = SensitivityHints.LookSensitive(table.Rows.Select(row => row[column]).Where(value => !IsEmpty(value)).Take(IOntologySampleChecker.MaxRows).Select(Table.CellText));
    }

    /// <summary>
    /// A detail's label: the ontology's <c>neurail.sensitivity</c>, the column's own label, or Confidential when its name
    /// looks personal or secret (<see cref="SensitivityHints"/>); otherwise the column's own label, or Internal.
    /// </summary>
    internal static Sensitivity SensitivityOf(string detail, OntologySlot slot, TableColumn column)
    {
        var labelled = OntologySensitivity.Label(slot);
        if (labelled == Sensitivity.Confidential || column.Sensitivity == Sensitivity.Confidential)
        {
            return Sensitivity.Confidential;
        }

        return labelled ?? (OntologySensitivity.Of(detail, slot) == Sensitivity.Confidential || SensitivityHints.IsSensitiveName(column.Name)
            ? Sensitivity.Confidential
            : column.Sensitivity ?? Sensitivity.Internal);
    }

    /// <summary>A detail's label as its column shows: the stricter of its own and every other detail's that reads the column.</summary>
    /// <param name="labels">The ontology's labels.</param>
    /// <param name="home">The table of the detail's thing (<see cref="HomeOf"/>).</param>
    /// <param name="detail">The detail.</param>
    /// <param name="slot">The detail, as the ontology describes it.</param>
    /// <param name="column">The column, as it was read.</param>
    /// <returns>The label.</returns>
    internal static Sensitivity LabelOf(OntologyColumnLabels labels, OntologyTableKey home, string detail, OntologySlot slot, TableColumn column) =>
        SensitivityHints.Stricter(SensitivityOf(detail, slot, column), labels.On(home, column.Name) ?? Sensitivity.Public);

    /// <summary>The table a thing's labels are found by.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>Its key.</returns>
    internal static OntologyTableKey HomeOf(OntologyDocument document, string thing) => OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing);
}
