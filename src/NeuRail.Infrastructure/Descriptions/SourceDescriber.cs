using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// Opens the description of what a Data Table reads (R6.2, R6.6): looks at the structure now, from the database's catalog
/// or the file's first rows, saves what changed and says it. A query is only read for the tables it names; it never runs.
/// </summary>
public sealed class SourceDescriber
{
    private readonly DataTableSource _tables;
    private readonly SourceDescriptionStore _store;

    /// <summary>Creates the describer.</summary>
    /// <param name="tables">Reads the structures.</param>
    /// <param name="store">The descriptions.</param>
    internal SourceDescriber(DataTableSource tables, SourceDescriptionStore store) => (_tables, _store) = (tables, store);

    /// <summary>The most tables of one query that are shown.</summary>
    public const int MaxTables = 20;

    /// <summary>Opens the description of a file or a sheet.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The store's reference.</param>
    /// <param name="path">The file's path, with its sheet; a workbook with none is read by its first.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="WidgetException">The file can't be read as a table.</exception>
    public async Task<SourceDescriptions> OpenFileAsync(Guid workspaceId, string source, string path, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TableDescriber.Limit);
        try
        {
            var look = await _tables.LookAsync(source, path, limit.Token).ConfigureAwait(false);
            return await SaveAsync(workspaceId, [look], cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the file took longer than {TableDescriber.Limit.TotalSeconds:0} seconds.", "Use a smaller file, or a sheet with fewer columns.");
        }
    }

    /// <summary>Opens the descriptions of a table of a database, or of the tables a query names.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="credential">The database credential's name.</param>
    /// <param name="table">The table or view.</param>
    /// <param name="query">Or the query.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The descriptions, in the order the query names them.</returns>
    /// <exception cref="WidgetException">The database can't be read, or has no such table, or more than one.</exception>
    public async Task<SourceDescriptions> OpenDatabaseAsync(Guid workspaceId, string credential, string? table, string? query, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> wanted = query is null ? [table!] : QueryTables.Of(await _tables.TokensAsync(credential, query, cancellationToken).ConfigureAwait(false));
        var (structures, isCut) = await CatalogAsync(credential, cancellationToken).ConfigureAwait(false);
        var found = new List<SourceStructure>();
        foreach (var name in wanted)
        {
            var matches = SourceStructure.Named(name, structures, each => each.Name);
            if (matches.Count > 1)
            {
                throw new WidgetException($"{credential} has more than one table named {name}.", $"Write its schema too: {string.Join(" or ", matches.Take(5).Select(each => each.Name))}.");
            }

            found.AddRange(matches.Where(match => !found.Contains(match)));
        }

        if (found.Count == 0)
        {
            throw isCut
                ? new WidgetException("This database has more tables than NeuRail can look through, and this one isn't among the first.", "Use a credential that sees fewer tables.")
                : query is null
                    ? new WidgetException($"{credential} has no table or view named {table}.", "Check the name in the widget. The credential may also not be allowed to see it.")
                    : new WidgetException($"The SELECT names no table or view of {credential}.", "Check the names after FROM and JOIN.");
        }

        return await SaveAsync(workspaceId, [.. found.Take(MaxTables).Select(each => new SourceLook(each, null))], cancellationToken).ConfigureAwait(false);
    }

    private async Task<(IReadOnlyList<SourceStructure> Structures, bool IsCut)> CatalogAsync(string credential, CancellationToken cancellationToken)
    {
        try
        {
            return await _tables.StructuresAsync(credential, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException("Reading the database's list of tables took too long.", "Try again, or use a credential that sees fewer tables.");
        }
    }

    private async Task<SourceDescriptions> SaveAsync(Guid workspaceId, IReadOnlyList<SourceLook> looks, CancellationToken cancellationToken)
    {
        var document = SourceStructure.Document([.. looks.Select(look => look.Structure)]);
        var objects = new List<DescribedObject>();
        foreach (var ((structure, sample), thing) in looks.Zip(document.Classes.Keys))
        {
            var found = sample is null ? FoundTags.None : new FoundTags(TableDescriber.Hinted(sample, structure), ValuesSeen: true);
            var saved = await _store.SaveAsync(workspaceId, structure, found, isFresh: true, cancellationToken).ConfigureAwait(false)
                ?? throw new WidgetException("The name of this table or file, or those of its columns, are too long to describe.", "Give them shorter names.");

            // What a run would mask, so also the tags of a table that can't be told from this one.
            var rows = await _store.FindAsync(workspaceId, structure.Key.Source, [structure.Key.Table], cancellationToken).ConfigureAwait(false);
            var tags = new SharedTags(rows.Where(row => OntologyTableKey.Of(row.SourceName, row.Name).MayBe(structure.Key)));
            objects.Add(new DescribedObject(
                thing,
                structure.Source,
                structure.Name,
                saved.Row.DescribedAt,
                saved.Row.ValuesSeenAt is not null,
                structure.Columns.Select(column => (column.Name, Reason: tags.ReasonOf(column.Name))).Where(column => column.Reason is not null)
                    .DistinctBy(column => column.Name).ToDictionary(column => column.Name, column => column.Reason!.Value),
                saved.Change));
        }

        return new SourceDescriptions(document, objects);
    }
}

/// <summary>What NeuRail knows by itself of some tables or files.</summary>
/// <param name="Document">An ontology of drafts with one thing per object.</param>
/// <param name="Objects">The objects, in the document's order.</param>
public sealed record SourceDescriptions(OntologyDocument Document, IReadOnlyList<DescribedObject> Objects);

/// <summary>A described table or view, file or sheet.</summary>
/// <param name="Thing">Its thing in the document.</param>
/// <param name="Source">Its source: a credential's name, or a store's reference.</param>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="DescribedAt">When its structure was described (UTC).</param>
/// <param name="ValuesSeen">Whether values were looked at; if not, tags come from names only.</param>
/// <param name="Tags">The columns a run masks, by name, with why.</param>
/// <param name="Change">What changed since it was described before, if anything did.</param>
public sealed record DescribedObject(
    string Thing, string Source, string Name, DateTime DescribedAt, bool ValuesSeen, IReadOnlyDictionary<string, SensitivityHintReason> Tags, SourceChange? Change);
