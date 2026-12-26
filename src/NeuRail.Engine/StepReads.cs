using System.Globalization;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Engine;

/// <summary>
/// What one step read and wrote outside the run (spec §4, DEC-092), recorded by the step's store services: each file
/// with its SHA-256, each folder listing with a hash of its entries. A step that wrote, or read what can't be
/// fingerprinted (a database), is never served from the step cache.
/// </summary>
internal sealed class StepReads
{
    private readonly Lock _lock = new();
    private readonly List<SourceRead> _reads = [];
    private bool _wrote;
    private bool _unverifiable;
    private Sensitivity? _label;

    /// <summary>The reads, in order, without repeats.</summary>
    public IReadOnlyList<SourceRead> Reads
    {
        get
        {
            lock (_lock)
            {
                return [.. _reads];
            }
        }
    }

    /// <summary>Whether the step may be cached: it wrote nothing and every read was fingerprinted.</summary>
    public bool Cacheable
    {
        get
        {
            lock (_lock)
            {
                return !_wrote && !_unverifiable;
            }
        }
    }

    /// <summary>Records a read.</summary>
    public void Add(SourceRead read)
    {
        lock (_lock)
        {
            if (!_reads.Contains(read))
            {
                _reads.Add(read);
            }
        }
    }

    /// <summary>The highest label of the stores the step read or listed (DEC-099), or <see langword="null"/> when none had one.</summary>
    public Sensitivity? Label
    {
        get
        {
            lock (_lock)
            {
                return _label;
            }
        }
    }

    /// <summary>Raises <see cref="Label"/> to a store's label; it never falls.</summary>
    public void Raise(Sensitivity? label)
    {
        lock (_lock)
        {
            _label = Labels.Max(_label, label);
        }
    }

    /// <summary>Records that the step wrote to a store.</summary>
    public void Wrote()
    {
        lock (_lock)
        {
            _wrote = true;
        }
    }

    /// <summary>Records a read that can't be fingerprinted, such as a database query.</summary>
    public void Unverifiable()
    {
        lock (_lock)
        {
            _unverifiable = true;
        }
    }

    /// <summary>The hash of a folder's listing: each entry's path, kind, size and time.</summary>
    public static string ListingHash(IEnumerable<StoreItem> items) => ArtifactHash.OfText(string.Join('\n', items
        .OrderBy(item => item.Path, StringComparer.Ordinal)
        .Select(item => string.Create(CultureInfo.InvariantCulture, $"{item.Path}|{item.IsFolder}|{item.Size}|{item.Modified?.UtcTicks}|{item.ETag}"))));
}

/// <summary>One read of a step: a file's content or a folder's listing, and its hash then.</summary>
/// <param name="Kind">A file, a folder or a file's tags.</param>
/// <param name="Store">The store's name.</param>
/// <param name="Path">The file or folder inside the store.</param>
/// <param name="Hash">The file's SHA-256, the listing's hash or the tags' stamp.</param>
internal sealed record SourceRead(SourceReadKind Kind, string Store, string Path, string Hash)
{
    /// <summary>The label <i>Why did this run?</i> names when the read changed.</summary>
    public string Label => Kind == SourceReadKind.Tags ? "source-tags" : $"read:{Store}/{Path}";
}

/// <summary>What a <see cref="SourceRead"/> covers.</summary>
internal enum SourceReadKind
{
    /// <summary>A file's content.</summary>
    File,

    /// <summary>A folder's listing.</summary>
    Folder,

    /// <summary>What is known of a table file's sensitive columns.</summary>
    Tags,
}

/// <summary>
/// The step's view of the document stores (DEC-092): every list and read is recorded in <see cref="StepReads"/>, with the
/// file's SHA-256 (and kept in <see cref="ISourceFingerprints"/>), and an add marks the step as one that wrote. Widgets
/// see the same results as without it. A store read or listed raises the step's label to the store's (DEC-099); a write
/// doesn't, since nothing of the store reaches the step.
/// </summary>
internal sealed class RecordingDocumentStores(IDocumentStores inner, StepReads reads, SourceChecker checker) : IDocumentStores
{
    private readonly HashSet<string> _labelled = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        var items = await checker.ListAsync(store, folder, cancellationToken).ConfigureAwait(false);
        reads.Add(new SourceRead(SourceReadKind.Folder, store, folder, StepReads.ListingHash(items)));
        await LabelAsync(store, cancellationToken).ConfigureAwait(false);
        return items;
    }

    /// <inheritdoc />
    public async Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        var (content, hash) = await checker.ReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        reads.Add(new SourceRead(SourceReadKind.File, store, path, hash));
        try
        {
            await LabelAsync(store, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await content.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return content;
    }

    // Each store is asked once per step.
    private async Task LabelAsync(string store, CancellationToken cancellationToken)
    {
        bool first;
        lock (_labelled)
        {
            first = _labelled.Add(store);
        }

        if (first)
        {
            reads.Raise(await inner.SensitivityAsync(store, cancellationToken).ConfigureAwait(false));
        }
    }

    /// <inheritdoc />
    public Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
    {
        reads.Wrote();
        return inner.AddAsync(store, path, content, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken) => inner.SensitivityAsync(store, cancellationToken);
}

/// <summary>
/// The step's view of <see cref="IDataTableSource"/> (DEC-092): a file's or folder's read is fingerprinted like any store read;
/// a database read can't be, so its step is never cached. The file's store gives the step its label, as any store read
/// does (DEC-099).
/// </summary>
internal sealed class RecordingDataTableSource(IDataTableSource inner, IDocumentStores stores, StepReads reads, SourceChecker checker) : IDataTableSource
{
    /// <inheritdoc />
    public async Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Connection.IsEmpty && query.Store is { Length: > 0 } store && query.Path is { Length: > 0 } path)
        {
            var fingerprint = await FingerprintAsync(store, path, cancellationToken).ConfigureAwait(false);
            reads.Add(fingerprint);
            reads.Raise(await stores.SensitivityAsync(store, cancellationToken).ConfigureAwait(false));

            // The stamp is taken before the read: a tag added while it runs makes the next run read again, never the other
            // way round. A tag this read added itself is read again here, or the next run would run for nothing.
            var tags = await checker.TagsAsync(store, path, cancellationToken).ConfigureAwait(false);
            var shared = inner as SharedDataTableSource;

            // Rows the run holds for this read (R10.18) are the same rows only under the same tags: they were labelled
            // by them, so rows kept before a tag was added are read again. So are rows of a file that changed since: the
            // step records the file as it is now, and the step cache must not keep older rows under that.
            var table = await (shared is null ? inner.ReadAsync(query, cancellationToken) : shared.ReadAsync(query, Stamp(tags, fingerprint), cancellationToken)).ConfigureAwait(false);
            if (await checker.TagsAsync(store, path, cancellationToken).ConfigureAwait(false) is var now && now != tags)
            {
                tags = now;
                table = await (shared is null ? inner.ReadAsync(query, cancellationToken) : shared.RefreshAsync(query, Stamp(tags, fingerprint), cancellationToken)).ConfigureAwait(false);
            }

            reads.Add(new SourceRead(SourceReadKind.Tags, store, path, tags));
            return table;
        }

        reads.Unverifiable();
        return await inner.ReadAsync(query, cancellationToken).ConfigureAwait(false);
    }

    private static string Stamp(string tags, SourceRead fingerprint) => $"{tags}\n{fingerprint.Hash}";

    // A folder read as a table is its listing.
    private async Task<SourceRead> FingerprintAsync(string store, string path, CancellationToken cancellationToken)
    {
        if (!StoreFolder.IsFolder(path))
        {
            return new SourceRead(SourceReadKind.File, store, path, await checker.HashAsync(store, path, cancellationToken).ConfigureAwait(false));
        }

        var folder = StoreFolder.Of(path).TrimEnd('/');
        return new SourceRead(SourceReadKind.Folder, store, folder, StepReads.ListingHash(await checker.ListAsync(store, folder, cancellationToken).ConfigureAwait(false)));
    }
}

/// <summary>
/// Lists, reads and hashes store files for one step or one cache check (DEC-092): listings are kept for the step, so a
/// file's size and time come from its folder's listing, and an unchanged file's hash comes from
/// <see cref="ISourceFingerprints"/> instead of reading it again.
/// </summary>
internal sealed class SourceChecker(IDocumentStores stores, ISourceFingerprints? fingerprints, ISourceTags? tags, string workspaceId)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Store, string Folder), Lazy<Task<IReadOnlyList<StoreItem>>>> _listings = new();

    /// <summary>Lists a folder (once per checker; a failed listing is tried again next time).</summary>
    public async Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        var listing = _listings.GetOrAdd((store, folder), key => new Lazy<Task<IReadOnlyList<StoreItem>>>(() => stores.ListAsync(key.Store, key.Folder, cancellationToken)));
        try
        {
            return await listing.Value.ConfigureAwait(false);
        }
        catch
        {
            _listings.TryRemove(new KeyValuePair<(string, string), Lazy<Task<IReadOnlyList<StoreItem>>>>((store, folder), listing));
            throw;
        }
    }

    /// <summary>Reads a file whole and hashes it, keeping its fingerprint.</summary>
    /// <returns>The content, at its start, and its SHA-256.</returns>
    public async Task<(Stream Content, string Hash)> ReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        var copy = new MemoryStream();
        var source = await stores.OpenReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        await using (source.ConfigureAwait(false))
        {
            await source.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
        }

        copy.Position = 0;
        var hash = ArtifactHash.Of(copy.GetBuffer().AsSpan(0, (int)copy.Length));
        if (fingerprints is not null && await FileAsync(store, path, cancellationToken).ConfigureAwait(false) is { } file && file.Size == copy.Length)
        {
            await fingerprints.SaveAsync(workspaceId, file, hash, cancellationToken).ConfigureAwait(false);
        }

        return (copy, hash);
    }

    /// <summary>A file's SHA-256: from its fingerprint when its size and time are unchanged, else by reading it.</summary>
    public async Task<string> HashAsync(string store, string path, CancellationToken cancellationToken)
    {
        if (fingerprints is not null && await FileAsync(store, path, cancellationToken).ConfigureAwait(false) is { } file
            && await fingerprints.FindAsync(workspaceId, file, cancellationToken).ConfigureAwait(false) is { } known)
        {
            return known;
        }

        var (content, hash) = await ReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        await content.DisposeAsync().ConfigureAwait(false);
        return hash;
    }

    /// <summary>The stamp of what is known of a table file's sensitive columns; empty in a host that knows nothing.</summary>
    public Task<string> TagsAsync(string store, string path, CancellationToken cancellationToken) =>
        tags?.StampAsync(workspaceId, store, path, cancellationToken) ?? Task.FromResult(string.Empty);

    /// <summary>
    /// Whether a read is as it was: a folder lists the same entries, a file has the same hash. A store or file that can't
    /// be reached any more counts as changed.
    /// </summary>
    public async Task<bool> UnchangedAsync(SourceRead read, CancellationToken cancellationToken)
    {
        try
        {
            if (read.Kind == SourceReadKind.Tags)
            {
                return await TagsAsync(read.Store, read.Path, cancellationToken).ConfigureAwait(false) == read.Hash;
            }

            return read.Kind == SourceReadKind.Folder
                ? StepReads.ListingHash(await ListAsync(read.Store, read.Path, cancellationToken).ConfigureAwait(false)) == read.Hash
                : await FileAsync(read.Store, read.Path, cancellationToken).ConfigureAwait(false) is not null
                    && await HashAsync(read.Store, read.Path, cancellationToken).ConfigureAwait(false) == read.Hash;
        }
        catch (Exception exception) when (exception is Core.Widgets.WidgetException or IOException)
        {
            return false;
        }
    }

    // The file as its folder lists it, or null when the listing doesn't have it or the folder can't be listed.
    private async Task<SourceFile?> FileAsync(string store, string path, CancellationToken cancellationToken)
    {
        var slash = path.LastIndexOf('/');
        var folder = slash < 0 ? string.Empty : path[..slash];
        try
        {
            var item = (await ListAsync(store, folder, cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(entry => !entry.IsFolder && string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));
            return item is { Size: { } size } ? new SourceFile(store, item.Path, size, item.Modified, item.ETag) : null;
        }
        catch (Exception exception) when (exception is Core.Widgets.WidgetException or IOException)
        {
            return null;
        }
    }
}

/// <summary>Label arithmetic (DEC-099): the higher of two labels, an unknown one counting as nothing.</summary>
internal static class Labels
{
    /// <summary>The higher label; <see langword="null"/> only when both are unknown.</summary>
    public static Sensitivity? Max(Sensitivity? a, Sensitivity? b) => a is null ? b : b is null ? a : (Sensitivity)Math.Max((int)a.Value, (int)b.Value);
}
