using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tables;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// Opens the description of what a Data Table reads (R6.2, R6.6): looks at the structure now, from the database's catalog
/// or the file's first rows, saves what changed and says it. A query is only read for the tables it names; it never runs.
/// </summary>
public sealed class SourceDescriber
{
    private readonly DataTableSource _tables;
    private readonly SourceDescriptionStore _store;
    private readonly SourceEditStore _edits;

    /// <summary>Creates the describer.</summary>
    /// <param name="tables">Reads the structures.</param>
    /// <param name="store">The descriptions.</param>
    /// <param name="edits">What people said about them.</param>
    internal SourceDescriber(DataTableSource tables, SourceDescriptionStore store, SourceEditStore edits) => (_tables, _store, _edits) = (tables, store, edits);

    /// <summary>The most tables of one query that are shown.</summary>
    public const int MaxTables = 20;

    /// <summary>Opens the description of a file or a sheet.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The store's reference.</param>
    /// <param name="path">The file's path, with its sheet; a workbook with none is read by its first.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The description.</returns>
    /// <exception cref="WidgetException">The file can't be read as a table.</exception>
    public async Task<SourceDescriptions> OpenFileAsync(Guid workspaceId, string source, string path, CancellationToken cancellationToken) =>
        await SaveAsync(workspaceId, [await LookAsync(source, path, cancellationToken).ConfigureAwait(false)], cancellationToken).ConfigureAwait(false);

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

        return await SaveAsync(workspaceId, [.. found.Take(MaxTables).Select(each => new SourceLook(each, null))], cancellationToken, Math.Max(0, found.Count - MaxTables)).ConfigureAwait(false);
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

    /// <summary>
    /// Saves what a person said about tables or files (R6.8): the document is taken apart into edits. Saving one that wasn't
    /// changed accepts what the source is now, so no run reminds of it again.
    /// </summary>
    /// <param name="db">The workspace-scoped database the edits are saved in, by the caller and with its audit entry.</param>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The credential's name, or the store's reference.</param>
    /// <param name="sent">The document.</param>
    /// <param name="opened">The objects it was opened with.</param>
    /// <param name="user">Who saves it.</param>
    /// <param name="now">When (UTC).</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>What the save comes to; nothing is stored yet.</returns>
    /// <exception cref="WidgetException">The source can't be read.</exception>
    public async Task<SourceSave> EditAsync(
        NeuRailDbContext db, Guid workspaceId, string source, OntologyDocument sent, IReadOnlyList<OpenedObject> opened, string? user, DateTime now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(opened);
        var looks = await LookAsync(source, [.. opened.Select(each => each.Name)], cancellationToken).ConfigureAwait(false);
        if (looks.Count != opened.Count)
        {
            return SourceSave.Conflict;
        }

        var place = await _tables.PlaceOfAsync(source, cancellationToken).ConfigureAwait(false);
        var known = new List<(MergeObject Object, int Version)>();
        foreach (var look in looks)
        {
            var (tags, edited) = await KnownAsync(workspaceId, look, cancellationToken).ConfigureAwait(false);
            known.Add((new MergeObject(look.Structure, edited?.Edits ?? SourceEdits.None, tags.Keys.ToHashSet(StringComparer.Ordinal)), edited?.Version ?? 0));
        }

        if (known.Zip(opened).Any(each => each.First.Version != each.Second.Version || DescribedHash(each.First.Object.Structure, each.First.Object.Tagged) != each.Second.Described))
        {
            return SourceSave.Conflict;
        }

        var taken = new SourceMerge([.. known.Select(each => each.Object)]).Take(sent);
        if (taken.Problems.Count > 0 || taken.Unreasoned.Count > 0)
        {
            return new SourceSave(false, taken.Problems, taken.Unreasoned, [], []);
        }

        var changed = known.Zip(taken.Edits, (each, edits) => (each.Object.Structure, each.Object.Edits, each.Version, New: edits.Reviewed(each.Object.Structure, place)))
            .Where(each => !(each.New.IsEmpty && each.Edits.IsEmpty) && each.New.Write() != each.Edits.Write()).ToList();
        if (changed.Exists(each => each.New.Write().Length > SourceEdit.MaxEditsLength))
        {
            return new SourceSave(false, ["The names and descriptions are too long together. Shorten them."], [], [], []);
        }

        var added = changed.Count(each => each.Version == 0);
        if (added > 0 && await db.SourceEdits.CountAsync(cancellationToken).ConfigureAwait(false) + added > SourceEdit.MaxPerWorkspace)
        {
            return new SourceSave(false, [$"A workspace keeps changes to at most {SourceEdit.MaxPerWorkspace} tables and files."], [], [], []);
        }

        foreach (var (structure, _, version, edits) in changed)
        {
            if (!await SourceEditStore.PutAsync(db, structure, edits, version, user, now, cancellationToken).ConfigureAwait(false))
            {
                return SourceSave.Conflict;
            }
        }

        return new SourceSave(false, [], [], [.. changed.Select(each => each.Structure.Name)], taken.Lowered);
    }

    /// <summary>Opens the descriptions of tables or files by their exact names, as <see cref="EditAsync"/> takes them.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The credential's name, or the store's reference.</param>
    /// <param name="names">The names.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The descriptions.</returns>
    /// <exception cref="WidgetException">The source can't be read.</exception>
    public async Task<SourceDescriptions> OpenAsync(Guid workspaceId, string source, IReadOnlyList<string> names, CancellationToken cancellationToken) =>
        await SaveAsync(workspaceId, await LookAsync(source, names, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    // The objects by their exact names; fewer when one is gone.
    private async Task<IReadOnlyList<SourceLook>> LookAsync(string source, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        if (ReferenceSyntax.Store.HasReferences(source))
        {
            return [await LookAsync(source, names[0], cancellationToken).ConfigureAwait(false)];
        }

        var (structures, _) = await CatalogAsync(source, cancellationToken).ConfigureAwait(false);
        var byName = structures.DistinctBy(each => each.Name).ToDictionary(each => each.Name, StringComparer.Ordinal);
        return [.. names.Where(byName.ContainsKey).Select(name => new SourceLook(byName[name], null))];
    }

    private async Task<SourceLook> LookAsync(string source, string path, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TableDescriber.Limit);
        try
        {
            return await _tables.LookAsync(source, path, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new WidgetException($"Reading the file took longer than {TableDescriber.Limit.TotalSeconds:0} seconds.", "Use a smaller file, or a sheet with fewer columns.");
        }
    }

    // The structure with NeuRail's own tags: one that a run finds meanwhile makes the document an old one.
    private static string DescribedHash(SourceStructure structure, IEnumerable<string> tagged) =>
        SourcePlace.Hash([structure.Fingerprint, .. tagged.Order(StringComparer.Ordinal)]);

    // What a run would mask by itself, so also the tags of a table that can't be told from this one; and its own edits.
    private async Task<(Dictionary<string, SensitivityHintReason> Tags, EditedObject? Edited)> KnownAsync(Guid workspaceId, SourceLook look, CancellationToken cancellationToken)
    {
        var structure = look.Structure;
        var rows = await _store.FindAsync(workspaceId, structure.Key.Source, [structure.Key.Table], cancellationToken).ConfigureAwait(false);
        var tags = new SharedTags(rows.Where(row => OntologyTableKey.Of(row.SourceName, row.Name).MayBe(structure.Key)));
        var edited = await _edits.FindAsync(workspaceId, structure.Key.Source, [structure.Key.Table], cancellationToken).ConfigureAwait(false);
        return (
            structure.Columns.Select(column => (column.Name, Reason: tags.ReasonOf(column.Name))).Where(column => column.Reason is not null)
                .DistinctBy(column => column.Name).ToDictionary(column => column.Name, column => column.Reason!.Value),
            edited.FirstOrDefault(each => each.Object == structure.Object) is { } found ? found.For(structure.Name) : null);
    }

    private async Task<SourceDescriptions> SaveAsync(Guid workspaceId, IReadOnlyList<SourceLook> looks, CancellationToken cancellationToken, int more = 0)
    {
        var found = new List<(SourceLook Look, SavedDescription Saved, Dictionary<string, SensitivityHintReason> Tags, EditedObject? Edited)>();
        foreach (var look in looks)
        {
            var tags = look.Sample is null ? FoundTags.None : new FoundTags(TableDescriber.Hinted(look.Sample, look.Structure), ValuesSeen: true);
            var saved = await _store.SaveAsync(workspaceId, look.Structure, tags, isFresh: true, cancellationToken).ConfigureAwait(false)
                ?? throw new WidgetException("The name of this table or file, or those of its columns, are too long to describe.", "Give them shorter names.");
            var known = await KnownAsync(workspaceId, look, cancellationToken).ConfigureAwait(false);
            found.Add((look, saved, known.Tags, known.Edited));
        }

        var merged = new SourceMerge([.. found.Select(each => new MergeObject(each.Look.Structure, each.Edited?.Edits ?? SourceEdits.None, each.Tags.Keys.ToHashSet(StringComparer.Ordinal)))]);
        var place = found.Exists(each => each.Edited is not null) ? await _tables.PlaceOfAsync(found[0].Look.Structure.Source, cancellationToken).ConfigureAwait(false) : null;
        return new SourceDescriptions(merged.Document, merged.Generated, [.. found.Zip(merged.Names, (each, thing) => new DescribedObject(
            thing,
            each.Look.Structure.Source,
            each.Look.Structure.Name,
            each.Saved.Row.DescribedAt,
            each.Saved.Row.ValuesSeenAt is not null,
            each.Tags,
            each.Saved.Change,
            each.Edited?.Version ?? 0,
            DescribedHash(each.Look.Structure, each.Tags.Keys),
            place is null || each.Edited is null ? null : SourceReview.Of(each.Look.Structure, each.Edited.Edits, place)))], more);
    }
}

/// <summary>What a save of a source's document comes to.</summary>
/// <param name="IsConflict">Someone else saved it, or the source changed, since it was opened.</param>
/// <param name="Problems">What the document says that can't be kept.</param>
/// <param name="Unreasoned">The details whose tag was lowered with no reason.</param>
/// <param name="Changed">The tables or files whose edits changed; none when there is nothing to store.</param>
/// <param name="Lowered">The lowered tags, with their reasons, for the audit log.</param>
public sealed record SourceSave(
    bool IsConflict, IReadOnlyList<string> Problems, IReadOnlyList<string> Unreasoned, IReadOnlyList<string> Changed, IReadOnlyList<(string Change, string Why)> Lowered)
{
    /// <summary>The document was made on something older.</summary>
    internal static SourceSave Conflict { get; } = new(true, [], [], [], []);
}

/// <summary>An object as it was when its document was opened.</summary>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="Version">The version of its edits.</param>
/// <param name="Described">The hash of its structure and of NeuRail's own tags.</param>
public sealed record OpenedObject(string Name, int Version, string Described);

/// <summary>What is known of some tables or files.</summary>
/// <param name="Document">An ontology with one thing per object: what NeuRail found, with what people said about it.</param>
/// <param name="Generated">What NeuRail found by itself.</param>
/// <param name="Objects">The objects, in the document's order.</param>
/// <param name="More">How many more tables the query names than are shown.</param>
public sealed record SourceDescriptions(OntologyDocument Document, OntologyDocument Generated, IReadOnlyList<DescribedObject> Objects, int More);

/// <summary>A described table or view, file or sheet.</summary>
/// <param name="Thing">Its thing in the document.</param>
/// <param name="Source">Its source: a credential's name, or a store's reference.</param>
/// <param name="Name">Its name as the source writes it.</param>
/// <param name="DescribedAt">When its structure was described (UTC).</param>
/// <param name="ValuesSeen">Whether values were looked at; if not, tags come from names only.</param>
/// <param name="Tags">The columns NeuRail itself tags, by name, with why.</param>
/// <param name="Change">What changed since it was described before, if anything did.</param>
/// <param name="Version">The version of what people said about it; 0 for nothing yet.</param>
/// <param name="Described">The hash of its structure.</param>
/// <param name="Review">What changed since someone last saved or accepted it; <see langword="null"/> when nobody did.</param>
public sealed record DescribedObject(
    string Thing, string Source, string Name, DateTime DescribedAt, bool ValuesSeen, IReadOnlyDictionary<string, SensitivityHintReason> Tags, SourceChange? Change,
    int Version, string Described, SourceReview? Review);
