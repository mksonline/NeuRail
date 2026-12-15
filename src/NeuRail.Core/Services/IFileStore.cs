using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>Reads files uploaded to the current workspace, so widgets never touch the file system directly.</summary>
public interface IFileStore
{
    /// <summary>Opens a file for reading.</summary>
    /// <param name="file">The file reference from a widget property.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A readable stream; the caller disposes it.</returns>
    /// <exception cref="FileNotFoundException">The workspace has no such file.</exception>
    Task<Stream> OpenReadAsync(FileRef file, CancellationToken cancellationToken);
}
