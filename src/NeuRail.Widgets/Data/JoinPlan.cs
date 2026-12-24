using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Data;

/// <summary>
/// What a joined table is made of (R6.13): the thing its rows are of and the confirmed links followed from it, outward and
/// breadth first, so a row never becomes two. No thing comes twice on one way, and a link to itself, such as an employee's
/// manager, is followed once and no further. It reads nothing.
/// </summary>
/// <param name="Root">The thing the rows are of.</param>
/// <param name="Things">The things to read, each once, by name; the rows' own first.</param>
/// <param name="Links">The links followed, each after the one that leads to it.</param>
/// <param name="LeftOut">Confirmed links that can't be followed, and why.</param>
internal sealed record JoinPlan(string Root, IReadOnlyDictionary<string, JoinThing> Things, IReadOnlyList<JoinLink> Links, IReadOnlyList<string> LeftOut)
{
    /// <summary>The most links followed.</summary>
    public const int MaxLinks = 20;

    /// <summary>Plans the join.</summary>
    /// <param name="document">The ontology as a run uses it, under its workspace name.</param>
    /// <param name="sources">The sources linked to the map; <see langword="null"/> to use every source the ontology names.</param>
    /// <param name="rowsOf">The thing to give a row for each of; empty for the one whose links reach the most others.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="WidgetException">The map has no confirmed thing that can be read, or none by that name.</exception>
    public static JoinPlan Of(OntologyDocument document, IReadOnlyCollection<TableSource>? sources, string? rowsOf)
    {
        // Every read is under the map's own ontology, whatever ontology a linked Data Table names.
        var (reads, skipped) = OntologyContextPackBuilder.Reads(
            document,
            document.Classes.Keys.Where(thing => document.ValuesOf(thing) is null && document.IsConfirmed(thing)),
            sources is null ? null : [.. sources.Select(source => source with { Ontology = null })],
            document.Name,
            TableLimits.MaxRows);
        var things = reads.Select(read => JoinThing.Of(document, read)).OfType<JoinThing>().ToDictionary(thing => thing.Name, StringComparer.Ordinal);
        var root = RootOf(document, things, rowsOf);
        var (links, leftOut) = Follow(document, things, root, skipped);
        var used = links.Select(link => link.To.Name).Prepend(root.Name).Distinct(StringComparer.Ordinal);
        return new JoinPlan(root.Name, new OrderedDictionary<string, JoinThing>(used.Select(name => KeyValuePair.Create(name, things[name])), StringComparer.Ordinal), links, leftOut);
    }

    private static JoinThing RootOf(OntologyDocument document, Dictionary<string, JoinThing> things, string? rowsOf)
    {
        var candidates = document.Classes.Keys.Where(things.ContainsKey).ToList();
        if (candidates.Count == 0)
        {
            throw new WidgetException("The map has no confirmed thing whose data can be read, so there is nothing to join.", "Confirm the things and links to use on the map, and link their sources.");
        }

        if (rowsOf?.Trim() is { Length: > 0 } wanted)
        {
            return candidates.Find(name => string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)) is { } found
                ? things[found]
                : throw new WidgetException($"The map has no confirmed thing named \"{wanted}\" that can be read.", $"In One row per, write one of: {string.Join(", ", candidates.Take(20))}.");
        }

        return things[candidates.MaxBy(name => Follow(document, things, things[name], []).Links.Select(link => link.To.Name).Where(to => to != name).Distinct(StringComparer.Ordinal).Count())!];
    }

    private static (List<JoinLink> Links, List<string> LeftOut) Follow(OntologyDocument document, Dictionary<string, JoinThing> things, JoinThing root, IReadOnlyList<string> skipped)
    {
        var (links, leftOut) = (new List<JoinLink>(), new List<string>());
        var waiting = new Queue<(JoinThing Thing, JoinLink? By, HashSet<string> Way)>([(root, null, new(StringComparer.Ordinal) { root.Name })]);
        while (waiting.TryDequeue(out var at))
        {
            foreach (var name in document.SlotNamesOf(at.Thing.Name).Where(name => document.SlotOf(at.Thing.Name, name) is { } slot && document.IsLink(slot) && document.IsConfirmed(at.Thing.Name, name)))
            {
                var slot = document.SlotOf(at.Thing.Name, name)!;
                var target = slot.Range!;
                var isSelf = target == at.Thing.Name;
                if (document.ValuesOf(target) is not null || (at.Way.Contains(target) && !isSelf))
                {
                    continue;
                }

                if (WhyNot(document, things, at.Thing, name, slot, skipped) is { } why)
                {
                    Say(leftOut, why);
                    continue;
                }

                if (links.Count == MaxLinks)
                {
                    Say(leftOut, string.Create(CultureInfo.InvariantCulture, $"only the first {MaxLinks} links are followed"));
                    return (links, leftOut);
                }

                var link = new JoinLink(name, at.By, at.Thing, slot.Annotation(OntologyAnnotations.Column)!, things[target]);
                links.Add(link);
                if (!isSelf)
                {
                    waiting.Enqueue((link.To, link, new(at.Way, StringComparer.Ordinal) { target }));
                }
            }
        }

        return (links, leftOut);
    }

    private static string? WhyNot(OntologyDocument document, Dictionary<string, JoinThing> things, JoinThing from, string name, OntologySlot slot, IReadOnlyList<string> skipped)
    {
        var target = slot.Range!;
        if (slot.Multivalued == true)
        {
            return $"{from.Name}'s {name} can hold many values";
        }

        if (slot.Annotation(OntologyAnnotations.Column) is not { } column || !from.Reads(column))
        {
            return $"{from.Name}'s {name} says no column to match on";
        }

        if (!things.TryGetValue(target, out var to))
        {
            return skipped.FirstOrDefault(reason => reason.StartsWith(target + ":", StringComparison.Ordinal)) ?? $"{target}: it can't be read";
        }

        return to.IdColumn is null ? $"{target}: it has no confirmed ID to match on" : null;
    }

    private static void Say(List<string> reasons, string reason)
    {
        if (!reasons.Contains(reason, StringComparer.Ordinal))
        {
            reasons.Add(reason);
        }
    }
}

/// <summary>A thing of a joined table and its read.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Source">Where it lives, as <c>neurail.source</c> names it.</param>
/// <param name="Statement">The read as a trace shows it.</param>
/// <param name="Query">The read of its confirmed columns.</param>
/// <param name="Columns">Those columns, in the order the read gives them.</param>
/// <param name="Details">What the joined table shows of it: the details' names, with the columns they read.</param>
/// <param name="IdColumn">The column a link to it looks its value up in; <see langword="null"/> when it has no confirmed ID.</param>
internal sealed record JoinThing(string Name, string Source, string Statement, DataTableQuery Query, IReadOnlyList<string> Columns, IReadOnlyList<(string Name, string Column)> Details, string? IdColumn)
{
    /// <summary>Whether it is a folder of files (<see cref="StoreFolder"/>).</summary>
    public bool IsFolder => StoreFolder.IsFolder(Query.Path);

    /// <summary>Whether it is read from a document store, not a database.</summary>
    public bool IsFile => Query.Connection.IsEmpty;

    /// <summary>
    /// Finds one of its columns in its read. A database gives the columns asked for in their order, under names that fit
    /// formulas; a file gives them under its own names.
    /// </summary>
    /// <param name="table">The read.</param>
    /// <param name="column">The column, as the source names it.</param>
    /// <returns>Its index, or -1 when the read has no such column.</returns>
    public int IndexOf(Table table, string column)
    {
        if (IsFile)
        {
            return table.IndexOf(column);
        }

        var at = Columns.TakeWhile(each => !string.Equals(each, column, StringComparison.OrdinalIgnoreCase)).Count();
        return at < Math.Min(Columns.Count, table.Columns.Count) ? at : -1;
    }

    /// <summary>Whether a column is read.</summary>
    /// <param name="column">The column.</param>
    /// <returns><see langword="true"/> when it is one of <see cref="Columns"/>.</returns>
    public bool Reads(string column) => Columns.Contains(column, StringComparer.OrdinalIgnoreCase);

    /// <summary>A thing as a planned read gives it.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="read">The read.</param>
    /// <returns>The thing; <see langword="null"/> when the read would be refused.</returns>
    public static JoinThing? Of(OntologyDocument document, OntologyPlannedRead read)
    {
        var name = read.Thing;
        if (new OntologyQueryRule(document, SourceOf(read.Source)).ReadOf(document.HomeOf(name)!.Value.Table, name)?.Columns is not { Count: > 0 } columns)
        {
            return null;
        }

        var slots = document.SlotNamesOf(name).Where(slot => document.IsConfirmed(name, slot)).Select(slot => (Name: slot, Slot: document.SlotOf(name, slot)!)).ToList();
        var details = slots.Where(each => !document.IsLink(each.Slot)).Select(each => (each.Name, Column: OntologyNames.ColumnOf(each.Name, each.Slot))).ToList();

        // A link to a thing made from a column holds the value itself, which the row shows, once.
        var values = slots.Where(each => document.IsLink(each.Slot) && document.ValuesOf(each.Slot.Range!) is not null).Select(each => (each.Name, Column: OntologyNames.ColumnOf(each.Name, each.Slot)));
        details.AddRange(values.Where(each => !details.Exists(known => string.Equals(known.Column, each.Column, StringComparison.OrdinalIgnoreCase))).ToList());
        var id = document.IdentifierOf(name) is { } key && document.IsConfirmed(name, key) ? OntologyNames.ColumnOf(key, document.SlotOf(name, key)!) : null;
        return new JoinThing(name, read.Source, read.Statement, read.Query, columns, details, id);
    }

    private static string SourceOf(string source) => ReferenceSyntax.Store.ReferencedNames(source) is [var store] ? ReferenceSyntax.Store.Reference(store) : source;
}

/// <summary>A link a joined table follows: a value of one thing's row, looked up in the other's ID.</summary>
/// <param name="Name">The link's name.</param>
/// <param name="By">The link that leads to <paramref name="From"/>; <see langword="null"/> from the row itself.</param>
/// <param name="From">The thing that has the link.</param>
/// <param name="Column">The column of it that holds the value.</param>
/// <param name="To">The thing it points to.</param>
internal sealed record JoinLink(string Name, JoinLink? By, JoinThing From, string Column, JoinThing To)
{
    /// <summary>What the columns it gives are called after: <c>department_location</c>.</summary>
    public string Prefix { get; } = By is null ? Name : $"{By.Prefix}_{Name}";
}
