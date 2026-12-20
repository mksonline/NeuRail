using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// The artifact workspace's storage (DEC-092, spec §8): <c>GET /api/v1/storage</c> lists the caller's workspace's usage
/// by project, widget and kind; <c>POST /api/v1/projects/{id}/artifacts/clear</c> is <i>Clear cache</i> for a project
/// (renders only, or everything), audited. The Artifacts and Decisions views (DEC-093): <c>GET …/artifacts</c> (list),
/// <c>GET …/artifacts/{artifactId}</c> (versions and uses), <c>GET …/artifacts/{artifactId}/content</c> (a preview),
/// <c>POST …/artifacts/{artifactId}/pin</c>, <c>DELETE …/artifacts/{artifactId}</c> (to the trash, audited) and
/// <c>GET …/decisions</c> (each widget's latest inferences). Authenticated, antiforgery-checked and scoped to the caller's
/// workspace: another workspace's project or artifact is 404 and its usage is never listed. Previews of Confidential
/// artifacts are masked (DEC-079), and no artifact is ever served as a page or an inline SVG.
/// </summary>
internal static class ArtifactEndpoints
{
    /// <summary>Maps the endpoints.</summary>
    /// <param name="api">The API group.</param>
    public static void MapArtifactEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/storage", UsageAsync);
        api.MapPost("/projects/{id:guid}/artifacts/clear", ClearAsync);
        api.MapGet("/projects/{id:guid}/artifacts", ListAsync);
        api.MapGet("/projects/{id:guid}/artifacts/{artifactId:guid}", DetailAsync);
        api.MapGet("/projects/{id:guid}/artifacts/{artifactId:guid}/content", ContentAsync);
        api.MapGet("/projects/{id:guid}/artifacts/{artifactId:guid}/download", DownloadAsync);
        api.MapPost("/projects/{id:guid}/artifacts/{artifactId:guid}/pin", PinAsync);
        api.MapDelete("/projects/{id:guid}/artifacts/{artifactId:guid}", DeleteAsync);
        api.MapGet("/projects/{id:guid}/decisions", DecisionsAsync);
    }

    /// <summary>The largest artifact the content endpoint previews.</summary>
    public const int MaxPreviewBytes = 2 * 1024 * 1024;

    /// <summary>What a masked value shows (DEC-079).</summary>
    public const string Mask = "••••";

    private const int MaxIdLength = 64;

    private static async Task<Results<NotFound, ValidationProblem, Ok<ArtifactListDto>>> ListAsync(
        Guid id, NeuRailDbContext db, ArtifactCatalog catalog, CancellationToken cancellationToken,
        string? workflowId = null, string? widgetId = null, string? runId = null, string? folder = null)
    {
        if (Problem(workflowId, widgetId, runId) is { } problem)
        {
            return problem;
        }

        ArtifactFolder? folderKind = folder switch
        {
            null or "" => null,
            "sources" => ArtifactFolder.Sources,
            "inferences" => ArtifactFolder.Inferences,
            "renders" => ArtifactFolder.Renders,
            "packages" => ArtifactFolder.Packages,
            "files" => ArtifactFolder.Files,
            _ => (ArtifactFolder)(-1),
        };
        if (folderKind == (ArtifactFolder)(-1))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["folder"] = ["The folder is sources, inferences, renders or packages."] });
        }

        var listing = await catalog.ListAsync(
            db.CurrentWorkspaceId!.Value, id, new ArtifactFilter { WorkflowId = workflowId, NodeId = widgetId, RunId = runId, Folder = folderKind }, cancellationToken);
        return listing is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new ArtifactListDto(
                [.. listing.Items.Select(Dto)],
                [.. listing.Runs.Select(run => new ArtifactRunDto(run.RunId, Utc(run.At), run.Read, run.Reused, run.Produced))],
                listing.Counts));
    }

    private static async Task<Results<NotFound, Ok<ArtifactDetailDto>>> DetailAsync(Guid id, Guid artifactId, NeuRailDbContext db, ArtifactCatalog catalog, CancellationToken cancellationToken)
    {
        var detail = await catalog.DetailAsync(db.CurrentWorkspaceId!.Value, id, artifactId, cancellationToken);
        return detail is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new ArtifactDetailDto(
                Dto(detail.Item),
                detail.Producer,
                [.. detail.Versions.Select(Dto)],
                [.. detail.Uses.Select(use => new ArtifactUseDto(use.RunId, use.StepId, use.Role, use.At))]));
    }

    // A preview: JSON and text as text (Confidential JSON with every value masked, Confidential text refused), PNG and
    // JPEG as images, everything else (SVG included) as bytes to download, never as a page the browser would run.
    private static async Task<IResult> ContentAsync(Guid id, Guid artifactId, HttpContext context, NeuRailDbContext db, ArtifactCatalog catalog, CancellationToken cancellationToken)
    {
        if (await catalog.OpenAsync(db.CurrentWorkspaceId!.Value, id, artifactId, cancellationToken) is not { } opened)
        {
            return TypedResults.NotFound();
        }

        await using var content = opened.Content;
        var artifact = opened.Artifact;
        if (artifact.Size > MaxPreviewBytes)
        {
            return TypedResults.Problem($"This artifact is larger than {MaxPreviewBytes / (1024 * 1024)} MB, too large to preview.", statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.ContentDisposition = "attachment";
        var confidential = artifact.Sensitivity == Sensitivity.Confidential;
        if (artifact.MediaType == "application/json")
        {
            if (!confidential)
            {
                return TypedResults.Bytes(bytes, "application/json");
            }

            JsonNode? json;
            try
            {
                json = JsonNode.Parse(bytes, documentOptions: new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 });
            }
            catch (System.Text.Json.JsonException)
            {
                json = null;
            }

            return TypedResults.Text(MaskValues(json)?.ToJsonString() ?? "null", "application/json", Encoding.UTF8);
        }

        if (confidential)
        {
            return TypedResults.Problem("This artifact was made from Confidential data, so it isn't previewed.", statusCode: StatusCodes.Status403Forbidden);
        }

        return artifact.MediaType switch
        {
            "text/plain" or "text/csv" or "text/markdown" => TypedResults.Bytes(bytes, "text/plain; charset=utf-8"),
            "image/png" or "image/jpeg" => TypedResults.Bytes(bytes, artifact.MediaType),
            _ => TypedResults.Bytes(bytes, "application/octet-stream"),
        };
    }

    // A file a widget made (DEC-099): the whole file, as bytes to save, never as a page; only the Files folder, so a cached
    // input or a step's working data isn't downloadable. Confidential files too, since they are the run's deliverables,
    // and every download is audited.
    private static async Task<IResult> DownloadAsync(
        Guid id, Guid artifactId, HttpContext context, NeuRailDbContext db, ArtifactCatalog catalog, AuditLog audit, CancellationToken cancellationToken)
    {
        var workspace = db.CurrentWorkspaceId!.Value;
        if (await catalog.OpenAsync(workspace, id, artifactId, cancellationToken) is not { } opened)
        {
            return TypedResults.NotFound();
        }

        if (opened.Artifact.Folder != ArtifactFolder.Files)
        {
            await opened.Content.DisposeAsync();
            return TypedResults.NotFound();
        }

        var actor = ApiEndpoints.Actor(context);
        var artifact = opened.Artifact;
        await audit.WriteAsync(
            new AuditEntry(AuditEventTypes.FileDownloaded, actor.UserId, workspace, $"{id:N} {artifactId:N}: {artifact.Size} {artifact.Sensitivity}", actor.IpAddress),
            cancellationToken);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Stream(opened.Content, "application/octet-stream", FileLink.NameOf(artifact));
    }

    private static async Task<Results<NotFound, NoContent>> PinAsync(Guid id, Guid artifactId, ArtifactPinDto input, NeuRailDbContext db, ArtifactMaintenance maintenance, CancellationToken cancellationToken) =>
        await maintenance.PinAsync(db.CurrentWorkspaceId!.Value, id, artifactId, input.Pinned, cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, Guid artifactId, HttpContext context, NeuRailDbContext db, ArtifactMaintenance maintenance, AuditLog audit, CancellationToken cancellationToken)
    {
        var workspace = db.CurrentWorkspaceId!.Value;
        if (await maintenance.TrashAsync(workspace, id, artifactId, cancellationToken) is not { } bytes)
        {
            return TypedResults.NotFound();
        }

        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.ArtifactDeleted, actor.UserId, workspace, $"{id:N} {artifactId:N}: {bytes}", actor.IpAddress), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<DecisionsDto>>> DecisionsAsync(
        Guid id, NeuRailDbContext db, ArtifactCatalog catalog, CancellationToken cancellationToken, string? workflowId = null)
    {
        if (Problem(workflowId, null, null) is { } problem)
        {
            return problem;
        }

        var found = await catalog.DecisionsAsync(db.CurrentWorkspaceId!.Value, id, workflowId ?? "main", cancellationToken);
        return found is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new DecisionsDto([.. found.Select(node => new WidgetDecisionsDto(
                node.NodeId,
                node.RunId,
                node.At,
                [.. node.Artifacts.SelectMany(kept => kept.Inferences.Select(inference => Decision(kept.Artifact, inference)))]))]));
    }

    private static DecisionDto Decision(ArtifactRef artifact, Inference inference)
    {
        if (artifact.Sensitivity != Sensitivity.Confidential)
        {
            return new DecisionDto(artifact.Id, Masked: false, inference);
        }

        string? Hide(string? text) => text is null ? null : Mask;
        return new DecisionDto(artifact.Id, Masked: true, inference with
        {
            Answer = Hide(inference.Answer),
            Correction = Hide(inference.Correction),
            Alternatives = [.. inference.Alternatives.Select(alternative => alternative with { Value = Mask })],
            Evidence = [.. inference.Evidence.Select(evidence => evidence with { Text = Hide(evidence.Text) })],
        });
    }

    private static ValidationProblem? Problem(string? workflowId, string? widgetId, string? runId)
    {
        foreach (var (name, value) in new[] { ("workflowId", workflowId), ("widgetId", widgetId), ("runId", runId) })
        {
            if (value is { Length: 0 or > MaxIdLength })
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [name] = [$"An id has 1 to {MaxIdLength} characters."] });
            }
        }

        return null;
    }

    // Every value masked, keys and shape kept, so a Confidential artifact's structure can be seen but none of its data.
    private static JsonNode? MaskValues(JsonNode? node) => node switch
    {
        JsonObject json => new JsonObject(json.Select(pair => KeyValuePair.Create(pair.Key, MaskValues(pair.Value)))),
        JsonArray items => new JsonArray([.. items.Select(MaskValues)]),
        null => null,
        _ => JsonValue.Create(Mask),
    };

    private static ArtifactDto Dto(ArtifactItem item)
    {
        var artifact = item.Artifact;
        return new ArtifactDto(
            artifact.Id,
            artifact.Name,
            artifact.Hash,
            ArtifactNames.FolderName(artifact.Folder),
            artifact.Kind,
            artifact.Subject,
            artifact.Qualifier,
            artifact.MediaType,
            artifact.Size,
            artifact.Sensitivity?.ToString(),
            item.WorkflowId,
            item.NodeId,
            Utc(item.CreatedAt),
            Utc(item.LastUsedAt),
            item.Pinned,
            item.Runs,
            item.LastRunId,
            item.LastRole);
    }

    private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));

    private static async Task<Ok<StorageUsageDto>> UsageAsync(NeuRailDbContext db, ArtifactMaintenance maintenance, CancellationToken cancellationToken)
    {
        var usage = await maintenance.UsageAsync(db.CurrentWorkspaceId!.Value, cancellationToken);
        return TypedResults.Ok(new StorageUsageDto(
            [.. usage.Items.Select(item => new StorageUsageItemDto(
                item.ProjectId, item.ProjectName, item.WorkflowId, item.NodeId, item.Widget, ArtifactNames.FolderName(item.Folder), item.Kind, item.Count, item.Bytes))],
            usage.KeptBytes,
            usage.TrashBytes,
            usage.QuotaBytes));
    }

    private static async Task<Results<NotFound, Ok<ArtifactsClearedDto>>> ClearAsync(
        Guid id, ArtifactClearDto input, HttpContext context, NeuRailDbContext db, ArtifactMaintenance maintenance, AuditLog audit, CancellationToken cancellationToken)
    {
        var workspace = db.CurrentWorkspaceId!.Value;
        if (await maintenance.ClearAsync(workspace, id, input.RendersOnly, cancellationToken) is not { } cleared)
        {
            return TypedResults.NotFound();
        }

        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(
            new AuditEntry(AuditEventTypes.ArtifactsCleared, actor.UserId, workspace, $"{id:N} {(input.RendersOnly ? "renders" : "all")}: {cleared.Count}", actor.IpAddress),
            cancellationToken);
        return TypedResults.Ok(new ArtifactsClearedDto(cleared.Count, cleared.Bytes));
    }
}
