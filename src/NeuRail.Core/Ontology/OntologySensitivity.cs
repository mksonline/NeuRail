using NeuRail.Core.Data;

namespace NeuRail.Core.Ontology;

/// <summary>
/// A detail's effective sensitivity (spec §5.5b): its <c>neurail.sensitivity</c> label when it has one, otherwise
/// Confidential when its name or column suggests personal or secret data (<see cref="SensitivityHints"/>), otherwise
/// Internal; never below the column's own label or the source's floor. Shared by Peek, the Data Map, Data Table and Chat.
/// </summary>
public static class OntologySensitivity
{
    /// <summary>The label a detail states in <c>neurail.sensitivity</c>, or <see langword="null"/> when it states none (or one NeuRail doesn't know).</summary>
    /// <param name="slot">The detail.</param>
    /// <returns>The label.</returns>
    public static Sensitivity? Label(OntologySlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return slot.Annotation(OntologyAnnotations.Sensitivity) is { } text && Enum.TryParse<Sensitivity>(text.Trim(), ignoreCase: true, out var label) && Enum.IsDefined(label)
            ? label
            : null;
    }

    /// <summary>A detail's effective label.</summary>
    /// <param name="detail">The detail's name.</param>
    /// <param name="slot">The detail.</param>
    /// <param name="floor">The column's or the source's label, which the result never goes below; <see langword="null"/> for none.</param>
    /// <returns>The label its values are shown and sent with.</returns>
    public static Sensitivity Of(string detail, OntologySlot slot, Sensitivity? floor = null)
    {
        ArgumentNullException.ThrowIfNull(slot);
        var own = Label(slot)
            ?? (SensitivityHints.IsSensitiveName(detail) || SensitivityHints.IsSensitiveName(slot.Annotation(OntologyAnnotations.Column))
                ? Sensitivity.Confidential
                : Sensitivity.Internal);
        return floor is { } least ? SensitivityHints.Stricter(own, least) : own;
    }

    /// <summary>The effective labels of a thing's details, links included, by the column they read: the detail's <c>neurail.column</c> or its name.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="floor">The source's floor, or <see langword="null"/>.</param>
    /// <returns>The labels, by column name, case ignored.</returns>
    public static IReadOnlyDictionary<string, Sensitivity> Columns(OntologyDocument document, string thing, Sensitivity? floor = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var labels = new Dictionary<string, Sensitivity>(StringComparer.OrdinalIgnoreCase);
        foreach (var detail in document.SlotNamesOf(thing))
        {
            if (document.SlotOf(thing, detail) is { } slot)
            {
                // Two details on one column: the stricter label counts, so neither can lower it for the other.
                var column = slot.Annotation(OntologyAnnotations.Column) ?? detail;
                var label = Of(detail, slot, floor);
                labels[column] = labels.TryGetValue(column, out var known) ? SensitivityHints.Stricter(known, label) : label;
            }
        }

        return labels;
    }

    /// <summary>
    /// The table with each column labelled: the stricter of its own label, the ontology's label for it and the floor.
    /// With an ontology, a column it doesn't label is Confidential when its name suggests so, and also whenever any labelled
    /// column is Confidential: a renamed or computed column (<c>SELECT email AS contact</c>) can't be traced to its detail,
    /// so it fails closed. With no ontology (<paramref name="labels"/> is <see langword="null"/>), a column is
    /// Confidential when its name or the values read suggest so (<see cref="SensitivityHints.Suggest"/>, DEC-108):
    /// tagging doesn't wait for an ontology to be attached, and an attached one replaces the suggestions with its labels.
    /// Text, previews and prompts made from the result mask Confidential columns (redaction at the source).
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="labels">The ontology's labels by column, or <see langword="null"/> when the read has no ontology.</param>
    /// <param name="floor">The source's floor, or <see langword="null"/>.</param>
    /// <returns>The labelled table; the same one when nothing changes.</returns>
    public static Table Apply(Table table, IReadOnlyDictionary<string, Sensitivity>? labels, Sensitivity? floor)
    {
        ArgumentNullException.ThrowIfNull(table);
        var changed = false;
        var anyConfidential = labels?.Values.Contains(Sensitivity.Confidential) == true;
        var hinted = labels is null
            ? SensitivityHints.Suggest(table).Select(hint => hint.Column).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        var columns = table.Columns.Select(column =>
        {
            var label = column.Sensitivity;
            if (labels is not null && labels.TryGetValue(column.Name, out var known))
            {
                label = label is { } own ? SensitivityHints.Stricter(own, known) : known;
            }
            else if (labels is not null && (anyConfidential || SensitivityHints.IsSensitiveName(column.Name)))
            {
                label = Sensitivity.Confidential;
            }
            else if (hinted?.Contains(column.Name) == true)
            {
                label = Sensitivity.Confidential;
            }

            if (floor is { } least)
            {
                label = label is { } current ? SensitivityHints.Stricter(current, least) : least;
            }

            changed |= label != column.Sensitivity;
            return label == column.Sensitivity ? column : column with { Sensitivity = label };
        }).ToList();
        return changed ? new Table(table.Name, columns, table.Rows, table.Sources) { Truncated = table.Truncated } : table;
    }
}
