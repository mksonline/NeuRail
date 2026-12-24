using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// The descriptions of a workspace's tables and files (the generated layer, DEC-132), in the <c>SourceDescriptions</c>
/// table. Saving only adds tags: a read that finds nothing, or a structure made again, removes none.
/// </summary>
/// <param name="contexts">The artifact store, for its workspace-fixed database contexts.</param>
/// <param name="time">The clock.</param>
public sealed class SourceDescriptionStore(FileArtifactStore contexts, TimeProvider time)
{
    // Twice as many as an ontology has details: more only comes from a file whose columns are renamed again and again.
    private const int MaxTags = OntologyLimits.MaxSlots * 2;

    // Enough for the most columns with names of ordinary length; a source with longer ones isn't described.
    private const int MaxColumnsLength = 500_000;

    /// <summary>The value tags of one file, over all its sheets, as a hash: another one means a tag was added (R6.5).</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="storeName">The store's name.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The hash; empty when no value of the file looked sensitive yet and nobody changed a tag.</returns>
    public async Task<string> StampAsync(Guid workspaceId, string storeName, string path, CancellationToken cancellationToken)
    {
        var key = OntologyTableKey.Of(ReferenceSyntax.Store.Reference(storeName), path);
        await using var db = contexts.Db(workspaceId);
        var rows = await db.SourceDescriptions.AsNoTracking()
            .Where(row => row.Source == key.Source && row.Table == key.Table && row.ValueTags != "[]")
            .OrderBy(row => row.Object)
            .Select(row => new { row.Object, row.ValueTags })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // And the tags people changed: a kept result must not show what is masked now, nor mask what shows. With what they
        // had seen of the source, so a kept reminder goes once someone has looked.
        var changed = (await SourceEditStore.FindAsync(db, key.Source, [key.Table], cancellationToken).ConfigureAwait(false))
            .Where(each => each.Edits.Columns.Values.Any(column => column.Label is not null))
            .SelectMany(each => each.Edits.Columns.OrderBy(column => column.Key, StringComparer.Ordinal)
                .SelectMany(column => new[] { column.Key, column.Value.Label?.ToString(), column.Value.Kind, column.Value.IsGone?.ToString() })
                .Prepend(each.Edits.Place).Prepend(each.Name));
        List<string?> parts = [.. rows.SelectMany(row => new[] { row.Object, row.ValueTags }), .. changed];
        return parts.Count == 0 ? string.Empty : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts))));
    }

    /// <summary>The descriptions of a source's tables or files, by the names labels are found by.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The source, as <see cref="OntologyTableKey.Source"/> writes it.</param>
    /// <param name="tables">The tables, as <see cref="OntologyTableKey.Table"/> writes them.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The descriptions.</returns>
    internal async Task<IReadOnlyList<SourceDescription>> FindAsync(Guid workspaceId, string source, IReadOnlyCollection<string> tables, CancellationToken cancellationToken)
    {
        await using var db = contexts.Db(workspaceId);
        var rows = await db.SourceDescriptions.AsNoTracking()
            .Where(row => row.Source == source && tables.Contains(row.Table))
            .OrderBy(row => row.Object)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        var stale = rows.Where(row => row.UsedAt < now.AddDays(-1)).Select(row => row.Id).ToList();
        if (stale.Count > 0)
        {
            try
            {
                await db.SourceDescriptions.Where(row => stale.Contains(row.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.UsedAt, now), cancellationToken).ConfigureAwait(false);
            }
            catch (DbException)
            {
                // Only the order in which unused descriptions go depends on it.
            }
        }

        return rows;
    }

    /// <summary>Saves an object's structure and adds the tags found; makes the description when there is none.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="structure">The structure.</param>
    /// <param name="found">What a look at its values found.</param>
    /// <param name="isFresh">Whether the structure was just read; if not, a stored one stays as it is.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The description; <see langword="null"/> when its names, or those of its columns, are too long to keep.</returns>
    internal async Task<SavedDescription?> SaveAsync(Guid workspaceId, SourceStructure structure, FoundTags found, bool isFresh, CancellationToken cancellationToken)
    {
        var (key, name) = (structure.Key, structure.Object);
        var columns = DescribedColumn.Write(structure.Columns);
        if (columns.Length > MaxColumnsLength || new[] { key.Source, key.Table, name, structure.Source, structure.Name }.Any(text => text.Length > SourceDescription.MaxNameLength))
        {
            return null;
        }

        for (var attempt = 0; ; attempt++)
        {
            await using var db = contexts.Db(workspaceId);
            var now = time.GetUtcNow().UtcDateTime;
            var row = await db.SourceDescriptions
                .FirstOrDefaultAsync(row => row.Source == key.Source && row.Table == key.Table && row.Object == name, cancellationToken).ConfigureAwait(false);
            var isNew = row is null;
            SourceChange? change = null;
            if (row is null)
            {
                row = new SourceDescription
                {
                    Id = Guid.NewGuid(),
                    Source = key.Source,
                    Table = key.Table,
                    Object = name,
                    SourceName = structure.Source,
                    Name = structure.Name,
                    Columns = columns,
                    ValueTags = "[]",
                    Fingerprint = structure.Fingerprint,
                    DescribedAt = now,
                    UsedAt = now,
                };
                db.SourceDescriptions.Add(row);
            }
            else if (isFresh && row.Fingerprint != structure.Fingerprint)
            {
                change = SourceChange.Between(DescribedColumn.Read(row.Columns), structure.Columns);
                (row.Fingerprint, row.DescribedAt, row.ReadHash) = (structure.Fingerprint, now, null);
            }

            row.Columns = isFresh ? columns : row.Columns;
            row.ReadHash = found.ReadHash ?? row.ReadHash;
            row.ValuesSeenAt ??= found.ValuesSeen ? now : null;
            row.ValueTags = Merge(row.ValueTags, found.Columns);
            if (!db.ChangeTracker.HasChanges())
            {
                return new SavedDescription(row, null);
            }

            row.Version++;
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                // Another maker saved it at the same moment: add to what it saved.
                continue;
            }

            if (isNew)
            {
                await TrimAsync(db, cancellationToken).ConfigureAwait(false);
            }

            return new SavedDescription(row, change);
        }
    }

    /// <summary>Deletes every description of a source and what people said about it, after the credential or store it is of.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="source">The credential's name, or the store's reference.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task that completes when they are gone.</returns>
    public static async Task RemoveAsync(NeuRailDbContext db, string source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var key = OntologyTableKey.SourceOf(source);
        await db.SourceDescriptions.Where(row => row.Source == key).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await SourceEditStore.RemoveAsync(db, key, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves a source's descriptions and edits to its new name, after the credential or store was renamed: its tags stay known, and
    /// a later source with the old name doesn't inherit them.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="from">The old name, as <see cref="RemoveAsync"/> takes it.</param>
    /// <param name="to">The new name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task that completes when they moved.</returns>
    public static async Task RenameAsync(NeuRailDbContext db, string from, string to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return;
        }

        var (old, key) = (OntologyTableKey.SourceOf(from), OntologyTableKey.SourceOf(to));
        if (old != key)
        {
            // No source had the new name, so what is there is left over from one that is gone.
            await RemoveAsync(db, to, cancellationToken).ConfigureAwait(false);
        }

        await db.SourceDescriptions.Where(row => row.Source == old)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Source, key).SetProperty(row => row.SourceName, to), cancellationToken).ConfigureAwait(false);
        await SourceEditStore.RenameAsync(db, old, key, to, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The value tags of a description.</summary>
    /// <param name="row">The description.</param>
    /// <returns>The columns' names.</returns>
    internal static IReadOnlyList<string> TagsOf(SourceDescription row) => JsonSerializer.Deserialize<List<string>>(row.ValueTags) ?? [];

    // Sorted, so the same tags are the same text whoever found them first.
    private static string Merge(string known, IReadOnlyCollection<string> found)
    {
        var tags = JsonSerializer.Deserialize<List<string>>(known) ?? [];
        var added = found.Except(tags, StringComparer.Ordinal).ToList();
        return added.Count == 0 ? known : JsonSerializer.Serialize(added.Concat(tags).Take(MaxTags).Order(StringComparer.Ordinal));
    }

    private static async Task TrimAsync(NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var extra = await db.SourceDescriptions.OrderByDescending(row => row.UsedAt).ThenByDescending(row => row.DescribedAt).ThenBy(row => row.Id)
            .Skip(SourceDescription.MaxPerWorkspace).Select(row => row.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (extra.Count > 0)
        {
            await db.SourceDescriptions.Where(row => extra.Contains(row.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
