using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The names people gave on a source, laid into NeuRail's guess (R6.12): a table that enters a map brings its given name,
/// its columns' names and that it was confirmed. A table that is on the map already keeps what the map calls it, so
/// nothing there looks changed.
/// </summary>
public static class SourceNames
{
    /// <summary>Lays the given names into a guess.</summary>
    /// <param name="suggested">What NeuRail drafted.</param>
    /// <param name="layers">What people said, one thing per table or file (<see cref="OntologyLayers.Over"/>).</param>
    /// <param name="map">The ontology the guess is for; <see langword="null"/> for an empty one.</param>
    /// <returns>The guess; the same one when nobody named anything in it.</returns>
    public static OntologyDocument Given(OntologyDocument suggested, OntologyDocument layers, OntologyDocument? map)
    {
        ArgumentNullException.ThrowIfNull(suggested);
        ArgumentNullException.ThrowIfNull(layers);
        foreach (var (name, said) in layers.Classes)
        {
            if (layers.HomeOf(name) is { } home && At(suggested, home).FirstOrDefault() is { } thing)
            {
                suggested = Given(suggested, thing, home, name, said, map is null ? [] : [.. At(map, home)], map);
            }
        }

        return suggested;
    }

    private static OntologyDocument Given(OntologyDocument suggested, string thing, OntologyHome home, string name, OntologyClass said, List<string> onMap, OntologyDocument? map)
    {
        if (onMap.Count == 0 && string.Equals(said.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Confirmed, StringComparison.OrdinalIgnoreCase))
        {
            suggested = OntologyMapEdits.Confirm(suggested, thing);
        }

        // Only a column somebody named is written down beside its detail.
        foreach (var (detail, slot) in said.SlotUsage)
        {
            if (slot.Annotation(OntologyAnnotations.Column) is { } column && (onMap.Count == 0 || onMap.Exists(each => Reading(map!, each, column) == detail)))
            {
                suggested = Renamed(suggested, thing, column, detail);
            }
        }

        // With no name given a table's thing has the table's own, which no name is when it has a number in brackets.
        var isGiven = name != home.Table && !name.StartsWith(home.Table + " (", StringComparison.Ordinal);
        return isGiven && !suggested.Classes.ContainsKey(name) && OntologyMapEdits.IsName(name) && (onMap.Count == 0 || onMap.Contains(name))
            ? OntologyMapEdits.Rename(suggested, thing, name)
            : suggested;
    }

    private static OntologyDocument Renamed(OntologyDocument document, string thing, string column, string to)
    {
        if (Reading(document, thing, column) is not { } from || from == to || document.SlotNamesOf(thing).Contains(to, StringComparer.Ordinal))
        {
            return document;
        }

        try
        {
            // A draft link loses the column it is named after with its name, so it is written down first.
            return OntologyMapEdits.RenameSlot(OntologyMapEdits.SetSlot(document, thing, from, slot => slot.WithAnnotation(OntologyAnnotations.Column, column)), thing, from, to).Document;
        }
        catch (ArgumentException)
        {
            // A name that can't be one here: the guess keeps its own.
            return document;
        }
    }

    private static string? Reading(OntologyDocument document, string thing, string column) =>
        document.SlotNamesOf(thing).FirstOrDefault(detail => document.SlotOf(thing, detail) is { } slot && OntologyNames.ColumnOf(detail, slot) == column);

    // The things of a table itself, not those made from one of its columns.
    private static IEnumerable<string> At(OntologyDocument document, OntologyHome home) =>
        document.Classes.Keys.Where(name => document.HomeOf(name) is { Column: null } at && at.Table == home.Table && string.Equals(at.Source, home.Source, StringComparison.OrdinalIgnoreCase));
}
