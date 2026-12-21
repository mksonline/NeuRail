using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>
/// The widgets' way into the workspace's document stores (<see cref="IDocumentStores"/>, R1.40): finds a store by name
/// in the caller's workspace (the DbContext's filter), lets its <see cref="DocumentStoreProvider"/> apply every store
/// rule, and turns a store problem into a <see cref="WidgetException"/> that says what to do, never a server path.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="providers">The providers by store kind.</param>
public sealed class WorkspaceDocumentStores(NeuRailDbContext db, DocumentStoreProviders providers) : IDocumentStores
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        var row = await FindAsync(store, cancellationToken).ConfigureAwait(false);
        var entries = await Guard(store, () => providers.For(row.Kind).BrowseAsync(row, folder, cancellationToken)).ConfigureAwait(false);
        return [.. entries.Select(entry => new StoreItem(entry.Path, entry.IsFolder, entry.Size)
        {
            Modified = entry.ModifiedAt is { } modified ? new DateTimeOffset(DateTime.SpecifyKind(modified, DateTimeKind.Utc)) : null,
        })];
    }

    /// <inheritdoc />
    public async Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        var row = await FindAsync(store, cancellationToken).ConfigureAwait(false);
        return await Guard(store, () => providers.For(row.Kind).OpenReadAsync(row, path, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
    {
        var row = await FindAsync(store, cancellationToken).ConfigureAwait(false);
        await Guard(store, async () =>
        {
            await providers.For(row.Kind).AddAsync(row, path, content, cancellationToken).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken) =>
        (await FindAsync(store, cancellationToken).ConfigureAwait(false)).Sensitivity;

    private async Task<DocumentStore> FindAsync(string store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var name = store.StartsWith(ReferenceSyntax.Store.Prefix, StringComparison.OrdinalIgnoreCase) ? store[ReferenceSyntax.Store.Prefix.Length..] : store;
        // Tracked: a OneDrive or Google Drive read may renew the stored token.
        return await db.DocumentStores.FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no document store named \"{name}\".", "Add it on the Document Stores page, or pick another store.");
    }

    private static async Task<T> Guard<T>(string store, Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (DocumentStoreException exception)
        {
            throw new WidgetException($"Document store \"{store}\": {exception.Message}", Recommendation(exception.Error), exception);
        }
    }

    private static string Recommendation(DocumentStoreError error) => error switch
    {
        DocumentStoreError.InvalidPath => "Write a path inside the store with / between folders, without . or .. parts.",
        DocumentStoreError.NotAllowed => "Change the store's settings on the Document Stores page, or pick another path.",
        DocumentStoreError.NotFound => "Browse the store on the Document Stores page, and pick a path it lists.",
        DocumentStoreError.TooLarge => "Use a smaller file, or ask the administrator to raise Flowchemy:DocumentStores:MaxFileBytes.",
        DocumentStoreError.AlreadyExists => "Choose another file name; a store never overwrites a file.",
        DocumentStoreError.NotConnected => "Connect the store on the Document Stores page.",
        _ => "Try again later, or Test the store on the Document Stores page.",
    };
}
