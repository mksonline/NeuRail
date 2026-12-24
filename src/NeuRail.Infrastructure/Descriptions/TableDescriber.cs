using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tables;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// The generated layer at a run (R6.2 to R6.4): gives a read the tags every earlier read found, and after the first whole
/// read of a table or file, or when its columns changed, describes it. Tags that can't be read fail the run, so rows are
/// never handed on with tags missing; a description that can't be made never does.
/// </summary>
/// <param name="store">The descriptions.</param>
/// <param name="edits">What people said about the sources.</param>
/// <param name="logger">The logger: ids only.</param>
internal sealed partial class TableDescriber(SourceDescriptionStore store, SourceEditStore edits, ILogger<TableDescriber> logger)
{
    /// <summary>How long describing one object may take, on top of the read.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>The tags known of what was read, this read's own included, and what people changed about them.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="query">What was read. One that labels the columns itself takes only what people marked Confidential.</param>
    /// <param name="read">The table read.</param>
    /// <param name="look">Reads the structure of the source; asked at most once, and only when it isn't known or a tag was lowered.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The tags, and the columns that show whatever the tags say.</returns>
    public async Task<(SharedTags Tags, LoweredResult Lowered)> ShareAsync(
        Guid workspaceId, DataTableQuery query, TableRead read, Func<CancellationToken, Task<SourceLooks>> look, CancellationToken cancellationToken)
    {
        // A query takes the tags of every table it may name.
        var key = read.Tokens is null ? OntologyTableKey.Of(read.Source, read.Named!) : (OntologyTableKey?)null;
        IReadOnlyList<string> names = key is { } one ? [one.Table]
            : [.. read.Tokens!.Where(token => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName or QueryTokenKind.Text)
                .Select(token => OntologyTableKey.Of(read.Source, token.Value).Table).Distinct()];
        var edited = (await edits.FindAsync(workspaceId, OntologyTableKey.SourceOf(read.Source), names, cancellationToken).ConfigureAwait(false))
            .Where(each => key is not { } table || each.Key.MayBe(table)).ToList();
        var raised = edited.SelectMany(each => each.Edits.Raised).ToList();
        if (!query.TagByHints)
        {
            return (new SharedTags([], raised), LoweredResult.None);
        }

        Task<SourceLooks>? looked = null;
        Task<SourceLooks> LookOnceAsync(CancellationToken token) => looked ??= look(token);
        var rows = key is { } whole ? await RowsAsync(workspaceId, read, whole, LookOnceAsync, cancellationToken).ConfigureAwait(false)
            : await store.FindAsync(workspaceId, OntologyTableKey.SourceOf(read.Source), names, cancellationToken).ConfigureAwait(false);

        if (read.Ontology is not null)
        {
            // It comes with the lowered tags laid in where it is silent (WorkspaceOntologies), so its labels say what shows.
            var used = edited.Where(each => each.Edits.Lowered.Any() && read.Lowered.Any(each.Key.MayBe)).ToList();
            return (new SharedTags(rows, raised), used.Count == 0 ? LoweredResult.None : await LookedAsync(workspaceId, looks => Due(used, looks), LoweredResult.None, LookOnceAsync, cancellationToken).ConfigureAwait(false));
        }

        var lowered = !edited.Exists(each => each.Edits.Lowered.Any()) || LoweredColumns.ShapeOf(read) is not { } shape ? LoweredResult.None
            : await LookedAsync(workspaceId, looks => LoweredColumns.Of(read, shape, edited, looks), LoweredResult.NotKnown(read, shape, edited), LookOnceAsync, cancellationToken).ConfigureAwait(false);
        return (new SharedTags(rows, raised), lowered);
    }

    // A source that can't be looked at says nothing of its columns, so none shows; the read itself never fails for it.
    private async Task<LoweredResult> LookedAsync(
        Guid workspaceId, Func<SourceLooks, LoweredResult> find, LoweredResult unknown, Func<CancellationToken, Task<SourceLooks>> look, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            return find(await look(limit.Token).ConfigureAwait(false));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Log.NotDescribed(logger, workspaceId, exception.GetType().Name);
            return unknown;
        }
    }

    // Which of the tables whose lowered tags are used changed since someone looked.
    private static LoweredResult Due(List<EditedObject> used, SourceLooks looks) => LoweredResult.None with
    {
        Due = [.. looks.All.SelectMany(look => used.Where(each => each.Object == look.Structure.Object && each.IsOf(look.Structure)).Select(each => (look.Structure.Name, Review: SourceReview.Of(look.Structure, each.Edits, looks.Place)))).Where(each => each.Review.IsDue)],
    };

    private async Task<List<SourceDescription>> RowsAsync(
        Guid workspaceId, TableRead read, OntologyTableKey key, Func<CancellationToken, Task<SourceLooks>> look, CancellationToken cancellationToken)
    {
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

        return rows;
    }

    private async Task<List<SourceDescription>> DescribeAsync(
        Guid workspaceId, TableRead read, OntologyTableKey key, List<SourceDescription> rows, Func<CancellationToken, Task<SourceLooks>> look, CancellationToken cancellationToken)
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

        var looks = (await look(cancellationToken).ConfigureAwait(false)).Named(read.Named!);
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

    /// <summary>Whether a whole read gives just these columns, as far as names say.</summary>
    /// <param name="columns">The columns.</param>
    /// <param name="table">The read.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public static bool NamesFit(IReadOnlyList<DescribedColumn> columns, Table table) =>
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

/// <summary>What a look at a source gave: all its tables and views, or the one file read.</summary>
/// <param name="All">The objects.</param>
/// <param name="IsCut">Whether the source has more than were looked at.</param>
/// <param name="Place">Where the source is (<see cref="SourcePlace"/>).</param>
internal sealed record SourceLooks(IReadOnlyList<SourceLook> All, bool IsCut, string Place)
{
    /// <summary>The objects a table's name can mean.</summary>
    /// <param name="table">The name, as a person writes it.</param>
    /// <returns>The objects.</returns>
    public IReadOnlyList<SourceLook> Named(string table) => All is [{ Structure.IsFile: true }] ? All : SourceStructure.Named(table, All, each => each.Structure.Name);
}
