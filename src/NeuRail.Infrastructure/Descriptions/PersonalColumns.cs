using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// The columns of an ontology's tables and files whose values looked personal in an earlier read (DEC-132), so an ontology
/// that states a lower label for one can be asked why (R7.14). A column a person lowered on its source, with a reason, is settled.
/// </summary>
public sealed class PersonalColumns
{
    private static readonly HashSet<string> Nothing = [];

    private readonly ILookup<OntologyTableKey, (SharedTags Tags, IReadOnlySet<string> Lowered)> _objects;
    private readonly Func<OntologyTableKey, IEnumerable<OntologyTableKey>> _same;

    private PersonalColumns(IEnumerable<(OntologyTableKey Key, SharedTags Tags, IReadOnlySet<string> Lowered)> objects)
    {
        _objects = objects.ToLookup(each => each.Key, each => (each.Tags, each.Lowered));
        _same = OntologyTableKey.Finder(_objects.Select(group => group.Key));
    }

    /// <summary>Finds what earlier reads tagged in the sources of an ontology's things. It reads no source.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="document">The ontology.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The columns.</returns>
    public static async Task<PersonalColumns> FindAsync(NeuRailDbContext db, OntologyDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(document);
        var homes = document.Classes.Keys.Select(thing => OntologyTableKey.Of(document, thing)).OfType<OntologyTableKey>().Select(key => (key.Source, key.Table)).ToHashSet();
        if (homes.Count == 0)
        {
            return new PersonalColumns([]);
        }

        // As one parameter each: an ontology can name more tables than a statement may have parameters.
        var sources = homes.Select(home => home.Source).Distinct(StringComparer.Ordinal).ToList();
        var tables = homes.Select(home => home.Table).Distinct(StringComparer.Ordinal).ToList();
        var rows = await db.SourceDescriptions.AsNoTracking()
            .Where(row => row.ValueTags != "[]" && EF.Parameter(sources).Contains(row.Source) && EF.Parameter(tables).Contains(row.Table))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var lowered = new Dictionary<(string Source, string Name), IReadOnlySet<string>>();
        foreach (var source in rows.Where(row => homes.Contains((row.Source, row.Table))).GroupBy(row => row.Source, StringComparer.Ordinal))
        {
            foreach (var each in await SourceEditStore.FindAsync(db, source.Key, [.. source.Select(row => row.Table).Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false))
            {
                lowered[(source.Key, each.Name)] = each.Edits.Lowered.ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }

        return new PersonalColumns(rows.Where(row => homes.Contains((row.Source, row.Table)))
            .Select(row => (OntologyTableKey.Of(row.SourceName, row.Name), new SharedTags([row]), lowered.GetValueOrDefault((row.Source, row.Name), Nothing))));
    }

    /// <summary>Whether a column's values looked personal, in any table or sheet the name may mean.</summary>
    /// <param name="table">The table.</param>
    /// <param name="column">The column, as the ontology names it.</param>
    /// <returns><see langword="true"/> when they did, and nobody lowered it on the source.</returns>
    public bool Has(OntologyTableKey table, string column) =>
        _same(table).SelectMany(key => _objects[key]).Any(each => each.Tags.Holds(column, each.Lowered, isPart: true));
}
