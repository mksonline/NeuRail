using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Tests;

/// <summary>An in-memory <see cref="IDocumentStores"/>: one store's files by path, and every file added.</summary>
internal sealed class FakeDocumentStores : IDocumentStores
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Store, string Path, string Text)> Added { get; } = [];

    /// <summary>Files read as these bytes instead of their text in <see cref="Files"/>, such as pictures.</summary>
    public Dictionary<string, byte[]> Bytes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a binary file: listed like any other, read as its bytes.</summary>
    public void AddBytes(string path, byte[] content)
    {
        Files[path] = string.Empty;
        Bytes[path] = content;
    }

    public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        var prefix = folder.Length == 0 ? string.Empty : folder + "/";
        var items = Files.Keys
            .Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(path => path[prefix.Length..].Split('/')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new StoreItem(prefix + name, !Files.ContainsKey(prefix + name), null))
            .ToList();
        if (folder.Length > 0 && items.Count == 0)
        {
            throw new WidgetException($"The folder {folder} doesn't exist.");
        }

        return Task.FromResult<IReadOnlyList<StoreItem>>(items);
    }

    /// <summary>The store's label, as <see cref="SensitivityAsync"/> gives it; <see langword="null"/> when unknown.</summary>
    public Sensitivity? Label { get; set; }

    public Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken) => Task.FromResult(Label);

    public int Reads { get; private set; }

    public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult<Stream>(new MemoryStream(Bytes.TryGetValue(path, out var bytes) ? bytes : System.Text.Encoding.UTF8.GetBytes(Files[path])));
    }

    public async Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content);
        var text = await reader.ReadToEndAsync(cancellationToken);
        Files[path] = text;
        Added.Add((store, path, text));
    }
}
