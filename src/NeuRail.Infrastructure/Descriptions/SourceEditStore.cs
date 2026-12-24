using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>What people said about a workspace's tables and files (the edit layer), in the <c>SourceEdits</c> table. Nothing trims it.</summary>
/// <param name="contexts">The artifact store, for its workspace-fixed database contexts.</param>
internal sealed class SourceEditStore(FileArtifactStore contexts)
{
    /// <summary>The edits of a source's tables or files, by the names labels are found by.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="source">The source, as <see cref="OntologyTableKey.Source"/> writes it.</param>
    /// <param name="tables">The tables, as <see cref="OntologyTableKey.Table"/> writes them.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The edits.</returns>
    public async Task<IReadOnlyList<EditedObject>> FindAsync(Guid workspaceId, string source, IReadOnlyCollection<string> tables, CancellationToken cancellationToken)
    {
        await using var db = contexts.Db(workspaceId);
        return await FindAsync(db, source, tables, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><see cref="FindAsync(Guid, string, IReadOnlyCollection{string}, CancellationToken)"/> with a database at hand.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="source">The source.</param>
    /// <param name="tables">The tables.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The edits.</returns>
    public static async Task<IReadOnlyList<EditedObject>> FindAsync(NeuRailDbContext db, string source, IReadOnlyCollection<string> tables, CancellationToken cancellationToken)
    {
        var rows = await db.SourceEdits.AsNoTracking().Where(row => row.Source == source && tables.Contains(row.Table)).OrderBy(row => row.Object)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(Read)];
    }

    /// <summary>
    /// What people said on the sources of an ontology's things, to lay under it (<see cref="OntologyLayers"/>): one thing per
    /// edited table or file, by its name in the source unless they gave one, and one detail per edited column.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="map">The ontology.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The edits as a document; an empty one when nobody edited these sources.</returns>
    public static async Task<OntologyDocument> LayersAsync(NeuRailDbContext db, OntologyDocument map, CancellationToken cancellationToken)
    {
        var keys = map.Classes.Keys.Select(thing => OntologyTableKey.Of(map, thing)).OfType<OntologyTableKey>().ToHashSet();
        var sources = keys.Select(key => key.Source).Distinct(StringComparer.Ordinal).ToList();
        var tables = keys.Select(key => key.Table).Distinct(StringComparer.Ordinal).ToList();
        if (sources.Count == 0)
        {
            return OntologyDocument.Empty;
        }

        // As one parameter each: an ontology can name more tables than a statement may have parameters.
        var rows = await db.SourceEdits.AsNoTracking().Where(row => EF.Parameter(sources).Contains(row.Source) && EF.Parameter(tables).Contains(row.Table))
            .OrderBy(row => row.Source).ThenBy(row => row.Object).ToListAsync(cancellationToken).ConfigureAwait(false);
        var homes = keys.Select(key => (key.Source, key.Table)).ToHashSet();
        return Document(rows.Where(row => homes.Contains((row.Source, row.Table))).Select(Read));
    }

    private static OntologyDocument Document(IEnumerable<EditedObject> objects)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        return OntologyDocument.Empty with { Classes = OntologyMap.Of(objects.Where(each => !each.Edits.IsEmpty).Select(each => (each.Edits.Name is { } given ? Free(taken, given) : Unnamed(taken, each.Name), Thing(each)))) };
    }

    private static OntologyClass Thing(EditedObject each)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var details = each.Edits.Columns.OrderBy(column => column.Key, StringComparer.Ordinal).Select(column =>
        {
            var name = Free(taken, column.Value.Name ?? column.Key);
            var slot = name == column.Key ? new OntologySlot() : new OntologySlot().WithAnnotation(OntologyAnnotations.Column, column.Key);
            return (name, SourceMerge.Edited(slot, column.Value));
        }).ToList();
        var thing = new OntologyClass { Slots = [.. details.Select(detail => detail.name)], SlotUsage = OntologyMap.Of(details) }
            .WithAnnotation(OntologyAnnotations.Source, each.Source).WithAnnotation(OntologyAnnotations.Table, each.Name);
        return SourceMerge.Edited(thing, each.Edits);
    }

    private static string Free(HashSet<string> taken, string wanted)
    {
        var name = wanted;
        for (var n = 2; !taken.Add(name); n++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{wanted}{n}");
        }

        return name;
    }

    // Nobody named it: a second table of the name gets a number no name has, so it isn't taken for one (SourceNames).
    private static string Unnamed(HashSet<string> taken, string table)
    {
        var name = table;
        for (var n = 2; !taken.Add(name); n++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{table} ({n})");
        }

        return name;
    }

    private static EditedObject Read(SourceEdit row) =>
        new(OntologyTableKey.Of(row.SourceName, row.Name), row.Object, row.Name, SourceEdits.Read(row.Edits), row.Version) { Source = row.SourceName };

    /// <summary>
    /// Sets the edits of one object in a database that is saved afterwards, together with the audit's entries. A row with no
    /// edits left stays, so its version never starts again.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="structure">The object as it is now.</param>
    /// <param name="edits">Its edits.</param>
    /// <param name="version">The version they were made on; 0 when it had none.</param>
    /// <param name="user">Who edited it.</param>
    /// <param name="now">When (UTC).</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns><see langword="false"/> when someone else saved in between.</returns>
    public static async Task<bool> PutAsync(
        NeuRailDbContext db, SourceStructure structure, SourceEdits edits, int version, string? user, DateTime now, CancellationToken cancellationToken)
    {
        var (key, name) = (structure.Key, structure.Object);
        var row = await db.SourceEdits.FirstOrDefaultAsync(row => row.Source == key.Source && row.Table == key.Table && row.Object == name, cancellationToken).ConfigureAwait(false);
        if ((row?.Version ?? 0) != version)
        {
            return false;
        }

        if (row is null)
        {
            row = new SourceEdit { Id = Guid.NewGuid(), Source = key.Source, Table = key.Table, Object = name, SourceName = structure.Source, Name = structure.Name, Edits = string.Empty };
            db.SourceEdits.Add(row);
        }

        (row.SourceName, row.Name, row.Edits, row.UpdatedAt, row.UpdatedBy) = (structure.Source, structure.Name, edits.Write(), now, user);
        row.Version++;
        return true;
    }

    /// <summary>Deletes the edits of a source, after the credential or store it is of.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="key">The source, as <see cref="OntologyTableKey.SourceOf"/> writes it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task that completes when they are gone.</returns>
    public static Task RemoveAsync(NeuRailDbContext db, string key, CancellationToken cancellationToken) =>
        db.SourceEdits.Where(row => row.Source == key).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Moves the edits of a source to its new name.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="from">The old name's key.</param>
    /// <param name="to">The new name's key.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>A task that completes when they moved.</returns>
    public static Task RenameAsync(NeuRailDbContext db, string from, string to, string name, CancellationToken cancellationToken) =>
        db.SourceEdits.Where(row => row.Source == from)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.Source, to).SetProperty(row => row.SourceName, name), cancellationToken);
}

/// <summary>The edits of one table or file.</summary>
/// <param name="Key">What its labels are found by.</param>
/// <param name="Object">Which object of the source it is (<see cref="SourceStructure.Object"/>).</param>
/// <param name="Name">Its name exactly as its source wrote it when it was saved.</param>
/// <param name="Edits">The edits.</param>
/// <param name="Version">The version to save on.</param>
internal sealed record EditedObject(OntologyTableKey Key, string Object, string Name, SourceEdits Edits, int Version)
{
    /// <summary>Its source as it was named when it was saved; <see langword="null"/> when that isn't known.</summary>
    public string? Source { get; init; }

    /// <summary>Whether a lowered tag of it holds for an object: only for the one it was given to, in the source it was given in.</summary>
    /// <param name="structure">The object.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool IsOf(SourceStructure structure) => Name == structure.Name && (Source is null || string.Equals(Source, structure.Source, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The edits as they count for an object. Two that differ only in case share them, but a lowered tag holds
    /// only for its own (<see cref="IsOf"/>).
    /// </summary>
    /// <param name="structure">The object.</param>
    /// <returns>The edits.</returns>
    public EditedObject For(SourceStructure structure) => IsOf(structure) ? this : this with
    {
        Edits = Edits with
        {
            Columns = Edits.Columns.Select(each => (each.Key, Value: each.Value.Label < Sensitivity.Confidential ? each.Value with { Label = null, From = null, Reason = null } : each.Value))
                .Where(each => !each.Value.IsEmpty).ToDictionary(each => each.Key, each => each.Value, StringComparer.Ordinal),
        },
    };
}
