using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Storage;

/// <summary>
/// The current workspace's uploaded files. Contents live at <c>&lt;data&gt;/files/&lt;workspaceId&gt;/&lt;fileId&gt;</c>
/// under server-generated names, and files are found through the workspace-scoped database, so another workspace's
/// file id is never found.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="storage">Where the files live.</param>
/// <param name="timeProvider">The clock for upload times.</param>
public sealed class WorkspaceFileStore(NeuRailDbContext db, IOptions<StorageOptions> storage, TimeProvider timeProvider) : IFileStore
{
    /// <inheritdoc />
    public async Task<Stream> OpenReadAsync(FileRef file, CancellationToken cancellationToken)
    {
        var stored = Guid.TryParse(file.Id, out var id)
            ? await db.Files.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken).ConfigureAwait(false)
            : null;
        return stored is null
            ? throw new FileNotFoundException($"This workspace has no file with the id \"{file.Id}\".", file.Name)
            : OpenRead(stored);
    }

    /// <summary>Opens a stored file's content.</summary>
    /// <param name="file">The file, found through the workspace-scoped database.</param>
    /// <returns>A readable stream; the caller disposes it.</returns>
    /// <exception cref="FileNotFoundException">The content is missing from the data directory.</exception>
    public Stream OpenRead(StoredFile file) =>
        new FileStream(PathOf(file), FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);

    /// <summary>Stores an upload in the current workspace and records it.</summary>
    /// <param name="projectId">The project the file belongs to, already found in the current workspace.</param>
    /// <param name="fileName">The name the user gave the file, kept for display only.</param>
    /// <param name="content">The file's content; the caller has checked its size and type.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    /// <returns>The recorded file.</returns>
    /// <exception cref="InvalidOperationException">There is no current workspace.</exception>
    public async Task<StoredFile> AddAsync(Guid projectId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(content);
        var file = new StoredFile
        {
            Id = Guid.NewGuid(),
            WorkspaceId = db.CurrentWorkspaceId ?? throw new InvalidOperationException("Files can only be stored in a workspace."),
            ProjectId = projectId,
            FileName = fileName,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
        };

        var path = PathOf(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true))
            {
                await content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                file.Length = target.Length;
            }

            db.Files.Add(file);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return file;
        }
        catch
        {
            db.ChangeTracker.Clear();
            File.Delete(path);
            throw;
        }
    }

    /// <summary>Deletes a stored file's record and content.</summary>
    /// <param name="file">The file, found through the workspace-scoped database.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <returns>A task that completes when the file is gone.</returns>
    public async Task DeleteAsync(StoredFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        db.Files.Remove(file);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        DeleteContent([file]);
    }

    /// <summary>Deletes the content of files whose records are already gone, for example after a project was deleted.</summary>
    /// <param name="files">The files.</param>
    public void DeleteContent(IEnumerable<StoredFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var file in files)
        {
            File.Delete(PathOf(file));
        }
    }

    /// <summary>The path of a stored file's content.</summary>
    /// <param name="file">The file.</param>
    /// <returns>An absolute path when the data directory is absolute.</returns>
    public string PathOf(StoredFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Path.Join(storage.Value.FilesDirectory, file.WorkspaceId.ToString("N"), file.Id.ToString("N"));
    }
}
