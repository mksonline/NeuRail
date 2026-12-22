using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>One store's files as bytes.</summary>
internal sealed class ByteStores : IDocumentStores
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StoreItem>>([.. Files.Keys.Select(path => new StoreItem(path, false, null))]);

    public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken) =>
        Files.TryGetValue(path, out var bytes)
            ? Task.FromResult<Stream>(new MemoryStream(bytes, writable: false))
            : throw new WidgetException($"The store has no file \"{path}\".");

    public Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();
}
