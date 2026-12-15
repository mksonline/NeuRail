using System.Globalization;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>Files of a project: <c>/api/v1/projects/{id}/files</c> (R1.15).</summary>
internal static class FileEndpoints
{
    /// <summary>
    /// The most files a workspace may hold, across its projects: with the upload limit, it bounds the disk space one
    /// workspace can take.
    /// </summary>
    public const int MaxPerWorkspace = 1000;

    /// <summary>Maps the file endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The upload limit.</param>
    public static void MapFileEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapGet("/projects/{id:guid}/files", ListAsync);
        api.MapPost("/projects/{id:guid}/files", UploadAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(limits.UploadBytes + (64 * 1024)));
        api.MapDelete("/projects/{id:guid}/files/{fileId:guid}", DeleteAsync);
    }

    private static StoredFileDto ToDto(StoredFile file) => new(file.Id, file.FileName, file.Length, ApiEndpoints.Utc(file.CreatedAt));

    /// <summary>The last segment of the name the browser sent, whichever separator it used, so every OS stores the same name.</summary>
    /// <param name="file">The uploaded file.</param>
    /// <returns>The file name, empty when there is none.</returns>
    internal static string FileNameOf(IFormFile? file) => Path.GetFileName((file?.FileName ?? string.Empty).Replace('\\', '/'));

    private static string Size(long bytes) => bytes switch
    {
        >= 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
        >= 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes"),
    };

    private static async Task<Results<NotFound, Ok<List<StoredFileDto>>>> ListAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var files = await db.Files.AsNoTracking().Where(file => file.ProjectId == id).ToListAsync(cancellationToken);
        return TypedResults.Ok(files.OrderByDescending(file => file.CreatedAt).Select(ToDto).ToList());
    }

    // The antiforgery token is checked by the API group's filter (header), so form binding doesn't check it again.
    private static async Task<Results<NotFound, ValidationProblem, Created<StoredFileDto>>> UploadAsync(
        Guid id,
        IFormFile? file,
        NeuRailDbContext db,
        WorkspaceFileStore files,
        DocumentParserRegistry parsers,
        NeuRailLimits limits,
        CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var fileName = FileNameOf(file);
        var problem = file is null || file.Length == 0 ? "Choose a file that isn't empty."
            : file.Length > limits.UploadBytes ? $"The file is larger than {Size(limits.UploadBytes)}."
            : fileName.Length is 0 or > StoredFile.MaxFileNameLength || fileName.Any(char.IsControl) ? "The file name is empty, too long or has control characters."
            : parsers.Find(fileName) is null ? $"NeuRail can read only these file types: {string.Join(", ", parsers.Extensions)}."
            : await db.Files.CountAsync(cancellationToken) >= MaxPerWorkspace ? $"A workspace may have at most {MaxPerWorkspace} files. Delete some first."
            : null;
        if (problem is not null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [problem] }, title: "The file can't be uploaded.");
        }

        await using var content = file!.OpenReadStream();
        var stored = await files.AddAsync(id, fileName, content, cancellationToken);
        return TypedResults.Created($"/api/v1/projects/{id}/files/{stored.Id}", ToDto(stored));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, Guid fileId, NeuRailDbContext db, WorkspaceFileStore files, CancellationToken cancellationToken)
    {
        var file = await db.Files.FirstOrDefaultAsync(row => row.Id == fileId && row.ProjectId == id, cancellationToken);
        if (file is null)
        {
            return TypedResults.NotFound();
        }

        await files.DeleteAsync(file, cancellationToken);
        return TypedResults.NoContent();
    }
}
