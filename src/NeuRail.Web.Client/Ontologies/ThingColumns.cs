using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A column of a thing's table, as NeuRail found it.</summary>
/// <param name="Name">What NeuRail calls its detail.</param>
/// <param name="Column">The column.</param>
/// <param name="Range">Its kind, when NeuRail knows it.</param>
/// <param name="Confidential">Whether NeuRail takes it for confidential.</param>
public sealed record ThingColumn(string Name, string Column, string? Range, bool Confidential);

/// <summary>The columns of a thing's table, from what NeuRail found when it read the source.</summary>
public static class ThingColumns
{
    /// <summary>The columns of the table a thing is a row of.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="suggested">What NeuRail drafted, or <see langword="null"/>.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The columns; none for a thing without data, or whose table NeuRail hasn't read.</returns>
    public static IReadOnlyList<ThingColumn> Of(OntologyDocument document, OntologyDocument? suggested, string thing)
    {
        ArgumentNullException.ThrowIfNull(document);
        return suggested is null || document.HomeOf(thing) is not { Column: null } home || suggested.Classes.Keys.FirstOrDefault(name => suggested.HomeOf(name) is { } other && other.Equals(home)) is not { } found
            ? []
            : [.. suggested.SlotNamesOf(found).Select(name => (name, slot: suggested.SlotOf(found, name))).Where(each => each.slot is not null).Select(each => new ThingColumn(
                each.name, OntologyMapEdits.ColumnOf(each.name, each.slot!), suggested.IsLink(each.slot!) ? null : each.slot!.Range, ThingLook.IsConfidential(each.name, each.slot!)))];
    }

    /// <summary>The columns none of the thing's details or links reads.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="suggested">What NeuRail drafted, or <see langword="null"/>.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The columns.</returns>
    public static IReadOnlyList<ThingColumn> Unread(OntologyDocument document, OntologyDocument? suggested, string thing)
    {
        var read = document.SlotNamesOf(thing).Select(name => document.SlotOf(thing, name) is { } slot ? OntologyMapEdits.ColumnOf(name, slot) : name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Of(document, suggested, thing).Where(column => !read.Contains(column.Column))];
    }

    /// <summary>Adds a detail that reads a column, as confidential as NeuRail takes the column to be.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="column">The column.</param>
    /// <returns>The new document and the detail.</returns>
    public static (OntologyDocument Document, string Detail) Add(OntologyDocument document, string thing, ThingColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var (added, detail) = OntologyMapEdits.AddDetail(document, thing, column.Name, column.Column == column.Name ? null : column.Column, column.Range);
        return (Guard(added, thing, detail, column), detail);
    }

    /// <summary>Points a detail at another column, which stays as confidential as NeuRail takes it to be.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <param name="detail">The detail.</param>
    /// <param name="column">The column.</param>
    /// <returns>The new document.</returns>
    public static OntologyDocument Read(OntologyDocument document, string thing, string detail, ThingColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var changed = OntologyMapEdits.SetSlot(document, thing, detail, slot => slot.WithAnnotation(OntologyAnnotations.Column, column.Column == detail ? null : column.Column));
        return OntologyMapEdits.Follow(document, changed, thing, detail) is { } name ? Guard(changed, thing, name, column) : changed;
    }

    private static OntologyDocument Guard(OntologyDocument document, string thing, string detail, ThingColumn column) =>
        column.Confidential && document.SlotOf(thing, detail) is { } slot && !ThingLook.IsConfidential(detail, slot) ? OntologyMapEdits.MarkConfidential(document, thing, detail) : document;
}
