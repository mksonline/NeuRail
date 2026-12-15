using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit;

/// <summary>A file store that keeps files in memory, for widget tests.</summary>
public sealed class InMemoryFileStore : IFileStore
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    /// <summary>Stores a text file and returns its reference.</summary>
    /// <param name="name">The file name, for example <c>sample.md</c>.</param>
    /// <param name="content">The file's text, stored as UTF-8.</param>
    /// <returns>The reference to put in a widget's file property.</returns>
    public FileRef Add(string name, string content)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Add(new FileRef($"file-{_files.Count + 1}", name), content);
    }

    /// <summary>
    /// Stores a text file under a given reference, for workflows that already name the file, such as the document
    /// summary fixture's <c>{ "id": "sample-md", "name": "sample.md" }</c>.
    /// </summary>
    /// <param name="file">The reference to store the file under; its id must be new.</param>
    /// <param name="content">The file's text, stored as UTF-8.</param>
    /// <returns>The same reference.</returns>
    /// <exception cref="ArgumentException">The reference has no id, or the store already has a file with that id.</exception>
    public FileRef Add(FileRef file, string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(file.Id, nameof(file));
        ArgumentNullException.ThrowIfNull(content);
        _files.Add(file.Id, Encoding.UTF8.GetBytes(content));
        return file;
    }

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(FileRef file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return !file.IsEmpty && _files.TryGetValue(file.Id, out var bytes)
            ? Task.FromResult<Stream>(new MemoryStream(bytes, writable: false))
            : throw new FileNotFoundException($"No file has the id \"{file.Id}\".", file.Name);
    }
}
