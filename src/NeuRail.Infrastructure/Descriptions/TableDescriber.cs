using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Infrastructure.Tables;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// The generated layer at a run (R6.2 to R6.4): gives a read the tags every earlier read found, and after the first whole
/// read of a table or file, or when its columns changed, describes it. Tags that can't be read fail the run, so rows are
/// never handed on with tags missing; a description that can't be made never does.
/// </summary>
/// <param name="store">The descriptions.</param>
/// <param name="logger">The logger: ids only.</param>
internal sealed partial class TableDescriber(SourceDescriptionStore store, ILogger<TableDescriber> logger)
{
    /// <summary>How long describing one object may take, on top of the read.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>The tags known of what was read, this read's own included.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="query">What was read.</param>
    /// <param name="read">The table read.</param>
    /// <param name="look">Reads the structure of the objects the table's name can mean; asked only when it isn't known.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The tags.</returns>
    public async Task<SharedTags> ShareAsync(
        Guid workspaceId, DataTableQuery query, TableRead read, Func<CancellationToken, Task<IReadOnlyList<SourceLook>>> look, CancellationToken cancellationToken)
    {
        if (read.Tokens is { } tokens)
        {
            // A query makes no description and reads nothing more: it takes the tags of every table it may name.
            var names = tokens.Where(token => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName or QueryTokenKind.Text)
                .Select(token => OntologyTableKey.Of(read.Source, token.Value).Table).Distinct().ToList();
            return new SharedTags(await store.FindAsync(workspaceId, OntologyTableKey.SourceOf(read.Source), names, cancellationToken).ConfigureAwait(false));
        }

        var key = OntologyTableKey.Of(read.Source, read.Named!);
        var rows = (await store.FindAsync(workspaceId, key.Source, [key.Table], cancellationToken).ConfigureAwait(false))
            .Where(row => OntologyTableKey.Of(row.SourceName, row.Name).MayBe(key)).ToList();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            var saved = await DescribeAsync(workspaceId, read, key, rows, look, limit.Token).ConfigureAwait(false);
            rows = [.. saved, .. rows.Where(row => saved.TrueForAll(each => each.Id != row.Id))];
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Log.NotDescribed(logger, workspaceId, exception.GetType().Name);
        }

        return new SharedTags(rows);
    }

    private async Task<List<SourceDescription>> DescribeAsync(
        Guid workspaceId, TableRead read, OntologyTableKey key, List<SourceDescription> rows, Func<CancellationToken, Task<IReadOnlyList<SourceLook>>> look, CancellationToken cancellationToken)
    {
        var isFile = ReferenceSyntax.Store.HasReferences(read.Source);
        var known = isFile ? rows.Where(row => OntologyTableKey.Of(row.SourceName, row.Name) == key) : SourceStructure.Named(read.Named!, rows, row => row.Name);

        // Under an ontology a read holds only what is confirmed, so its columns don't say what the table's are.
        var hash = read.Ontology is null ? SourceStructure.HashOf(read.Table) : null;
        var saved = new List<SourceDescription>();
        var isKnown = false;
        foreach (var row in known.Where(row => Covers(row, read.Table, hash)))
        {
            isKnown = true;
            var structure = new SourceStructure(row.SourceName, row.Name, DescribedColumn.Read(row.Columns), isFile);
            var tags = Hinted(read.Table, structure);
            if (row.ValuesSeenAt is null || (hash is not null && row.ReadHash != hash) || tags.Except(SourceDescriptionStore.TagsOf(row), StringComparer.Ordinal).Any())
            {
                await SaveAsync(structure, new FoundTags(tags, ValuesSeen: true, hash), isFresh: false).ConfigureAwait(false);
            }
        }

        if (isKnown)
        {
            return saved;
        }

        var looks = await look(cancellationToken).ConfigureAwait(false);
        if (looks.Count == 0 && hash is not null)
        {
            // A name the catalog doesn't list, such as a synonym: what was read is all there is to say.
            looks = [new SourceLook(SourceStructure.OfRows(read.Source, read.Named!.Trim(), read.Table) with { IsFile = isFile }, null)];
        }

        var fits = looks.Where(each => NamesFit(each.Structure.Columns, read.Table)).ToHashSet();
        foreach (var each in looks)
        {
            // A name that may be one of several tables: each takes the tags, and only the one that was read is known as read.
            var tags = Hinted(read.Table, each.Structure).Union(each.Sample is { } sample ? Hinted(sample, each.Structure) : []).ToList();
            await SaveAsync(each.Structure, new FoundTags(tags, ValuesSeen: true, fits.Count == 0 || fits.Contains(each) ? hash : null), isFresh: true).ConfigureAwait(false);
        }

        return saved;

        async Task SaveAsync(SourceStructure structure, FoundTags found, bool isFresh)
        {
            if (await store.SaveAsync(workspaceId, structure, found, isFresh, cancellationToken).ConfigureAwait(false) is { } result)
            {
                saved.Add(result.Row);
            }
        }
    }

    /// <summary>The columns of an object whose values in some rows look sensitive.</summary>
    /// <param name="table">The rows.</param>
    /// <param name="structure">The object.</param>
    /// <returns>The columns, as the source writes them.</returns>
    public static List<string> Hinted(Table table, SourceStructure structure)
    {
        var names = SharedTags.Of(structure);
        return [.. SensitivityHints.Suggest(table).Where(hint => hint.Reason == SensitivityHintReason.Values).SelectMany(hint => names.Sources(hint.Column)).Distinct(StringComparer.Ordinal)];
    }

    private static bool Covers(SourceDescription row, Table table, string? hash)
    {
        var columns = DescribedColumn.Read(row.Columns);
        return hash is null
            ? SharedTags.Of(new SourceStructure(row.SourceName, row.Name, columns, IsFile: false)).Knows(table)
            : row.ReadHash == hash || (row.ReadHash is null && NamesFit(columns, table));
    }

    private static bool NamesFit(IReadOnlyList<DescribedColumn> columns, Table table) =>
        TableBuilder.NamesOf([.. columns.Select(column => column.Name)]).Take(TableLimits.MaxColumns)
            .SequenceEqual(table.Columns.Select(column => column.Name), StringComparer.OrdinalIgnoreCase);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A table read in workspace {WorkspaceId} couldn't be described: {Error}")]
        public static partial void NotDescribed(ILogger logger, Guid workspaceId, string error);
    }
}

/// <summary>An object's structure as just read, with the rows looked at to type it, if any.</summary>
/// <param name="Structure">The structure.</param>
/// <param name="Sample">The first rows of a file; <see langword="null"/> for a database, whose catalog holds no values.</param>
internal sealed record SourceLook(SourceStructure Structure, Table? Sample);
