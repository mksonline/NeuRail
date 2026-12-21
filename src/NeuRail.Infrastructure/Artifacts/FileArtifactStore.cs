using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Security;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Artifacts;

/// <summary>
/// The artifact workspace on disk (spec §2–§3, §6, DEC-092): files under
/// <c>&lt;data&gt;/artifacts/ws-&lt;workspace&gt;/projects/&lt;project&gt;--p&lt;id8&gt;/&lt;workflow&gt;/&lt;widget&gt;--n&lt;node&gt;/&lt;folder&gt;/</c>,
/// named <c>&lt;subject&gt;--&lt;kind&gt;[--&lt;qualifier&gt;]--&lt;hash8&gt;.&lt;ext&gt;</c>, catalogued in <c>Artifacts</c>, with
/// <c>_project.json</c>, <c>_widget.json</c> and <c>_index.json</c> beside them so the catalog can be rebuilt. Every path
/// is built from ids and slugs; every catalog query runs in a context fixed to the caller's workspace. Thread-safe.
/// </summary>
public sealed partial class FileArtifactStore
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FolderLocks = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<(Guid Workspace, Guid Project, string Workflow, string Node), string> _nodeFolders = new();
    private readonly StorageOptions _storage;
    private readonly ArtifactOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<FileArtifactStore> _logger;
    private readonly DbContextOptions<NeuRailDbContext> _db;

    /// <summary>Creates the store.</summary>
    /// <param name="storage">Where the data directory and database are.</param>
    /// <param name="options">The artifact limits.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public FileArtifactStore(IOptions<StorageOptions> storage, IOptions<ArtifactOptions> options, TimeProvider time, ILogger<FileArtifactStore> logger)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(options);
        _storage = storage.Value;
        _options = options.Value;
        _time = time;
        _logger = logger;
        _db = new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite(_storage.ConnectionString).Options;
    }

    /// <summary>The artifact limits.</summary>
    public ArtifactOptions Options => _options;

    /// <summary>A workspace's artifact folder: the full id, so two workspaces never share a folder.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>The folder's path.</returns>
    public string WorkspaceFolder(Guid workspaceId) => Path.GetFullPath(Path.Join(_storage.DataDirectory, "artifacts", "ws-" + workspaceId.ToString("N")));

    /// <summary>Finds the node's kept artifact under an operation key.</summary>
    /// <param name="at">The node.</param>
    /// <param name="operationKey">The operation key.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The artifact, or <see langword="null"/> when none is kept or its file is gone.</returns>
    public async Task<ArtifactRef?> FindAsync(ArtifactLocation at, string operationKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(at);
        await using var db = Db(at.WorkspaceId);
        var row = await Node(db.Artifacts, at)
            .Where(row => row.OpKey == operationKey && row.Status == ArtifactStatus.Kept)
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return row is not null && File.Exists(FullPath(at.WorkspaceId, row.RelativePath)) ? ToRef(row) : null;
    }

    /// <summary>
    /// Keeps an artifact in the node's folder: the same content is one file, written once; a text artifact that looks
    /// like it holds a secret, or one over the size cap, is declined.
    /// </summary>
    /// <param name="at">The node.</param>
    /// <param name="draft">The artifact.</param>
    /// <param name="operationKey">Its operation key, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The kept artifact, or <see langword="null"/> when declined or the project isn't the workspace's.</returns>
    /// <exception cref="ArgumentException">The draft's names break a rule.</exception>
    public async Task<ArtifactRef?> PutAsync(ArtifactLocation at, ArtifactDraft draft, string? operationKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(draft);
        if (ArtifactNames.Problem(draft) is { } problem)
        {
            throw new ArgumentException(problem, nameof(draft));
        }

        if (draft.Content.Length > _options.MaxArtifactBytes)
        {
            ArtifactLog.Declined(_logger, at.NodeId, draft.Kind, "over the size cap");
            return null;
        }

        if (ArtifactNames.IsText(draft.MediaType) && SecretText.LooksSecret(Encoding.UTF8.GetString(draft.Content.Span)))
        {
            ArtifactLog.Declined(_logger, at.NodeId, draft.Kind, "it looks like it holds a secret");
            return null;
        }

        if (operationKey is not null && !ArtifactHash.IsHash(operationKey))
        {
            throw new ArgumentException("An operation key is a SHA-256 hash.", nameof(operationKey));
        }

        await using var db = Db(at.WorkspaceId);
        if (!await db.Projects.AnyAsync(project => project.Id == at.ProjectId, cancellationToken))
        {
            return null;
        }

        var nodeFolder = await NodeFolderAsync(at, cancellationToken);
        var hash = ArtifactHash.Of(draft.Content.Span);
        var relative = $"{nodeFolder}/{ArtifactNames.FolderName(draft.Folder)}/{ArtifactNames.FileName(draft.Subject, draft.Kind, draft.Qualifier, hash, draft.MediaType)}";
        await WriteOnceAsync(FullPath(at.WorkspaceId, relative), draft.Content, cancellationToken);

        var now = _time.GetUtcNow().UtcDateTime;
        var row = await Node(db.Artifacts, at).FirstOrDefaultAsync(row => row.RelativePath == relative && row.OpKey == operationKey, cancellationToken);
        if (row is null)
        {
            row = new ArtifactRecord
            {
                Id = Guid.NewGuid(),
                ProjectId = at.ProjectId,
                WorkflowId = at.WorkflowId,
                NodeId = at.NodeId,
                DefinitionHash = at.DefinitionHash,
                Folder = draft.Folder,
                Kind = draft.Kind,
                Subject = draft.Subject,
                Qualifier = draft.Qualifier,
                Hash = hash,
                OpKey = operationKey,
                RelativePath = relative,
                Size = draft.Content.Length,
                MediaType = draft.MediaType,
                Sensitivity = draft.Sensitivity,
                ProducerVersion = $"{at.WidgetType}@{at.WidgetVersion.ToString(CultureInfo.InvariantCulture)}",
                CreatedAt = now,
                LastUsedAt = now,
            };
            db.Artifacts.Add(row);
        }
        else
        {
            row.Status = ArtifactStatus.Kept;
            row.TrashedAt = null;
            row.LastUsedAt = now;
            // Kept again under an operation key, it is the current answer for that key (DEC-107): a rebuild that gives
            // an earlier answer again must win over a later one, and FindAsync takes the newest.
            if (operationKey is not null)
            {
                row.CreatedAt = now;
            }

            // The same bytes kept again under a higher label take it (security review, Iteration 3 close): a store made
            // Confidential later must not leave its earlier files Internal. A label is never lowered here.
            if (draft.Sensitivity > row.Sensitivity)
            {
                row.Sensitivity = draft.Sensitivity;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await WriteFolderFilesAsync(db, at, nodeFolder, row, cancellationToken);
        return ToRef(row);
    }

    /// <summary>Opens a kept artifact of the node's workflow: the node's own, or one an upstream node handed over (DEC-097).</summary>
    /// <param name="at">The node.</param>
    /// <param name="artifact">The artifact.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="FileNotFoundException">The node has no such artifact, or its file is gone.</exception>
    public async Task<Stream> OpenReadAsync(ArtifactLocation at, ArtifactRef artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(artifact);
        await using var db = Db(at.WorkspaceId);
        var row = Guid.TryParse(artifact.Id, out var id)
            ? await Workflow(db.Artifacts, at).FirstOrDefaultAsync(row => row.Id == id && row.Status == ArtifactStatus.Kept, cancellationToken)
            : null;
        if (row is null)
        {
            throw new FileNotFoundException("This workflow has no such artifact.");
        }

        return Open(at.WorkspaceId, row.RelativePath);
    }

    /// <summary>Lists the node's kept artifacts, newest first.</summary>
    /// <param name="at">The node.</param>
    /// <param name="query">Which ones.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The artifacts.</returns>
    public async Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactLocation at, ArtifactQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(query);
        await using var db = Db(at.WorkspaceId);
        var rows = Node(db.Artifacts, at).Where(row => row.Status == ArtifactStatus.Kept);
        if (query.Folder is { } folder)
        {
            rows = rows.Where(row => row.Folder == folder);
        }

        if (query.Kind is { } kind)
        {
            rows = rows.Where(row => row.Kind == kind);
        }

        if (query.Subject is { } subject)
        {
            rows = rows.Where(row => row.Subject == subject);
        }

        var found = await rows.OrderByDescending(row => row.CreatedAt).Take(Math.Clamp(query.MaxResults, 1, ArtifactQuery.MaxResultsLimit)).ToListAsync(cancellationToken);
        return [.. found.Select(ToRef)];
    }

    /// <summary>Records what steps used, and marks those artifacts as just used.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="uses">The uses.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when they are recorded.</returns>
    public async Task RecordUsesAsync(Guid workspaceId, IReadOnlyList<ArtifactUseEntry> uses, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uses);
        if (uses.Count == 0)
        {
            return;
        }

        await using var db = Db(workspaceId);
        var ids = uses.Select(use => use.ArtifactId).ToHashSet();
        var rows = await db.Artifacts.Where(row => ids.Contains(row.Id)).ToListAsync(cancellationToken);
        var known = rows.Select(row => row.Id).ToHashSet();
        foreach (var use in uses.Where(use => known.Contains(use.ArtifactId)))
        {
            db.ArtifactUses.Add(new ArtifactUseRecord
            {
                Id = Guid.NewGuid(),
                RootRunId = Cut(use.RunId, 64),
                RunId = Cut(use.RunId, 64),
                CallPath = Cut(use.CallPath, ArtifactRecord.MaxPathLength),
                StepId = Cut(use.StepId, 140),
                ArtifactId = use.ArtifactId,
                Role = use.Role,
                At = use.At.UtcDateTime,
            });
        }

        var now = _time.GetUtcNow().UtcDateTime;
        foreach (var row in rows)
        {
            row.LastUsedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Rebuilds a workspace's catalog from its <c>_index.json</c> files (spec §6): every listed artifact whose project
    /// still exists and whose file is still on disk gets its row back. Rows already there are left as they are.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the rebuild.</param>
    /// <returns>How many rows were added.</returns>
    public async Task<int> RebuildCatalogAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var root = WorkspaceFolder(workspaceId);
        var projects = Path.Join(root, "projects");
        if (!Directory.Exists(projects))
        {
            return 0;
        }

        await using var db = Db(workspaceId);
        var projectIds = (await db.Projects.Select(project => project.Id).ToListAsync(cancellationToken)).ToHashSet();
        var existing = (await db.Artifacts.Select(row => row.Id).ToListAsync(cancellationToken)).ToHashSet();
        var added = 0;
        foreach (var index in Directory.EnumerateFiles(projects, "_index.json", SearchOption.AllDirectories))
        {
            foreach (var row in ReadIndex(index))
            {
                if (projectIds.Contains(row.ProjectId) && existing.Add(row.Id) && Inside(root, row.RelativePath) && File.Exists(FullPath(workspaceId, row.RelativePath)))
                {
                    row.WorkspaceId = workspaceId;
                    row.Status = ArtifactStatus.Kept;
                    row.TrashedAt = null;
                    db.Artifacts.Add(row);
                    added++;
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>
    /// Deletes a deleted project's artifact folders, kept and in the trash (its catalog rows went with the project). Only
    /// folders whose <c>_project.json</c> names the project are deleted.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <returns>How many folders were deleted.</returns>
    public int DeleteProjectFolders(Guid workspaceId, Guid projectId)
    {
        var root = WorkspaceFolder(workspaceId);
        var projects = Path.Join(root, "projects");
        if (!Directory.Exists(projects))
        {
            return 0;
        }

        // The project's folder names, by their marker; the trash keeps the same names.
        var id = projectId.ToString("N");
        var names = Directory.EnumerateDirectories(projects, "*--p" + id[..8])
            .Concat(Directory.EnumerateDirectories(projects, "*--p" + ArtifactHash.OfText(id)[..32]))
            .Where(folder => MarkerId(Path.Join(folder, "_project.json")) == id)
            .Select(folder => Path.GetFileName(folder)!)
            .ToList();
        var deleted = 0;
        foreach (var folder in names.SelectMany(name => new[] { Path.Join(projects, name), Path.Join(root, "trash", "projects", name) }).Where(Directory.Exists))
        {
            Directory.Delete(folder, recursive: true);
            deleted++;
        }

        _nodeFolders.Keys.Where(key => key.Workspace == workspaceId && key.Project == projectId).ToList().ForEach(key => _nodeFolders.TryRemove(key, out _));
        return deleted;
    }

    /// <summary>A context fixed to one workspace, so the query filters scope every catalog query to it.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <returns>A new context; the caller disposes it.</returns>
    internal NeuRailDbContext Db(Guid workspaceId) => new(_db, new FixedWorkspaceContext(workspaceId));

    /// <summary>The full path of an artifact, checked to stay inside the workspace's folder.</summary>
    /// <exception cref="UnauthorizedAccessException">The path leaves the workspace's folder.</exception>
    internal string FullPath(Guid workspaceId, string relative)
    {
        var root = WorkspaceFolder(workspaceId);
        var full = Path.GetFullPath(Path.Join(root, relative));
        return Inside(root, relative) ? full : throw new UnauthorizedAccessException("An artifact path left its workspace's folder.");
    }

    /// <summary>Opens an artifact's file for reading.</summary>
    internal Stream Open(Guid workspaceId, string relative)
    {
        var path = FullPath(workspaceId, relative);
        return File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous)
            : throw new FileNotFoundException("The artifact's file is gone.");
    }

    /// <summary>Rewrites a node folder's <c>_index.json</c> from the catalog.</summary>
    internal async Task WriteIndexAsync(NeuRailDbContext db, Guid workspaceId, Guid projectId, string workflowId, string nodeId, string nodeFolder, CancellationToken cancellationToken)
    {
        var rows = await db.Artifacts.AsNoTracking()
            .Where(row => row.ProjectId == projectId && row.WorkflowId == workflowId && row.NodeId == nodeId)
            .OrderBy(row => row.CreatedAt)
            .ToListAsync(cancellationToken);
        var index = new JsonObject
        {
            ["projectId"] = projectId.ToString("N"),
            ["workflowId"] = workflowId,
            ["nodeId"] = nodeId,
            ["artifacts"] = new JsonArray([.. rows.Select(row => (JsonNode)new JsonObject
            {
                ["id"] = row.Id.ToString("N"),
                ["definitionHash"] = row.DefinitionHash,
                ["folder"] = ArtifactNames.FolderName(row.Folder),
                ["kind"] = row.Kind,
                ["subject"] = row.Subject,
                ["qualifier"] = row.Qualifier,
                ["hash"] = row.Hash,
                ["opKey"] = row.OpKey,
                ["path"] = row.RelativePath,
                ["size"] = row.Size,
                ["mediaType"] = row.MediaType,
                ["sensitivity"] = row.Sensitivity?.ToString(),
                ["producer"] = row.ProducerVersion,
                ["createdAt"] = row.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                ["pinned"] = row.Pinned,
            })]),
        };
        await WriteJsonAsync(FullPath(workspaceId, nodeFolder + "/_index.json"), index, cancellationToken);
    }

    // Reads reach the whole workflow of the project, never another project or workspace (the database is per workspace).
    private static IQueryable<ArtifactRecord> Workflow(IQueryable<ArtifactRecord> rows, ArtifactLocation at) =>
        rows.Where(row => row.ProjectId == at.ProjectId && row.WorkflowId == at.WorkflowId);

    private static IQueryable<ArtifactRecord> Node(IQueryable<ArtifactRecord> rows, ArtifactLocation at) =>
        rows.Where(row => row.ProjectId == at.ProjectId && row.WorkflowId == at.WorkflowId && row.NodeId == at.NodeId);

    private static bool Inside(string root, string relative)
    {
        if (relative.Length == 0 || relative.Contains('\\', StringComparison.Ordinal) || relative.Split('/').Any(part => part is "" or "." or ".."))
        {
            return false;
        }

        var full = Path.GetFullPath(Path.Join(root, relative));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    // The id shown to people: project and widget slugs come from the folder names, without their id tags.
    internal static ArtifactRef ToRef(ArtifactRecord row)
    {
        var parts = row.RelativePath.Split('/');
        var project = parts.Length > 1 ? Tagless(parts[1]) : "project";
        var widget = parts.Length > 3 ? Tagless(parts[3]) : "widget";
        return new ArtifactRef(
            row.Id.ToString("N"),
            ArtifactNames.DisplayId(project, row.WorkflowId, widget, row.Kind, row.Subject, row.Hash),
            row.Hash,
            row.Folder,
            row.Subject,
            row.Kind,
            row.MediaType,
            row.Size)
        {
            Qualifier = row.Qualifier,
            Sensitivity = row.Sensitivity,
        };
    }

    private static string Tagless(string folder) => folder.LastIndexOf("--", StringComparison.Ordinal) is > 0 and var tag ? folder[..tag] : folder;

    private static IEnumerable<ArtifactRecord> ReadIndex(string path)
    {
        JsonNode? index;
        try
        {
            index = JsonNode.Parse(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            yield break;
        }

        if (!Guid.TryParse(index?["projectId"]?.GetValue<string>(), out var projectId)
            || index!["workflowId"]?.GetValue<string>() is not { Length: > 0 and <= ArtifactRecord.MaxIdLength } workflowId
            || index["nodeId"]?.GetValue<string>() is not { Length: > 0 and <= ArtifactRecord.MaxIdLength } nodeId
            || index["artifacts"] is not JsonArray artifacts)
        {
            yield break;
        }

        foreach (var entry in artifacts.OfType<JsonObject>())
        {
            ArtifactRecord? row;
            try
            {
                row = Row(entry, projectId, workflowId, nodeId);
            }
            catch (Exception exception) when (exception is FormatException or InvalidOperationException or ArgumentException)
            {
                row = null;
            }

            if (row is not null)
            {
                yield return row;
            }
        }
    }

    // One index entry as a catalog row, or null when any part breaks the rules (an index may have been edited by hand).
    private static ArtifactRecord? Row(JsonObject entry, Guid projectId, string workflowId, string nodeId)
    {
        string? Text(string name) => entry[name]?.GetValue<string>();
        var folder = Text("folder") switch
        {
            "sources" => ArtifactFolder.Sources,
            "inferences" => ArtifactFolder.Inferences,
            "renders" => ArtifactFolder.Renders,
            "packages" => ArtifactFolder.Packages,
            "files" => ArtifactFolder.Files,
            _ => (ArtifactFolder?)null,
        };
        var opKey = Text("opKey");
        if (!Guid.TryParse(Text("id"), out var id) || folder is null
            || !ArtifactNames.IsKind(Text("kind")) || !ArtifactNames.IsSubject(Text("subject"))
            || (Text("qualifier") is { } qualifier && !ArtifactNames.IsKind(qualifier))
            || !ArtifactHash.IsHash(Text("hash")) || (opKey is not null && !ArtifactHash.IsHash(opKey))
            || Text("path") is not { Length: > 0 and <= ArtifactRecord.MaxPathLength } path
            || Text("mediaType") is not { Length: > 0 and <= 100 } mediaType)
        {
            return null;
        }

        return new ArtifactRecord
        {
            Id = id,
            ProjectId = projectId,
            WorkflowId = workflowId,
            NodeId = nodeId,
            DefinitionHash = Text("definitionHash") is { } definition && ArtifactHash.IsHash(definition) ? definition : new string('0', 64),
            Folder = folder.Value,
            Kind = Text("kind")!,
            Subject = Text("subject")!,
            Qualifier = Text("qualifier"),
            Hash = Text("hash")!,
            OpKey = opKey,
            RelativePath = path,
            Size = entry["size"]?.GetValue<long>() ?? 0,
            MediaType = mediaType,
            Sensitivity = Enum.TryParse<Core.Data.Sensitivity>(Text("sensitivity"), out var sensitivity) ? sensitivity : null,
            ProducerVersion = Cut(Text("producer") ?? "unknown@1", 140),
            CreatedAt = DateTime.TryParse(Text("createdAt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created) ? created : DateTime.UnixEpoch,
            LastUsedAt = DateTime.UnixEpoch,
            Pinned = entry["pinned"]?.GetValue<bool>() ?? false,
        };
    }

    // The node's folder relative to the workspace's, made with _project.json and _widget.json the first time; the slugs
    // are the labels then, and later renames keep the folder (spec §2: Tidy names renames them).
    private async Task<string> NodeFolderAsync(ArtifactLocation at, CancellationToken cancellationToken)
    {
        var key = (at.WorkspaceId, at.ProjectId, at.WorkflowId, at.NodeId);
        if (_nodeFolders.TryGetValue(key, out var known) && Directory.Exists(FullPath(at.WorkspaceId, known)))
        {
            return known;
        }

        var root = WorkspaceFolder(at.WorkspaceId);
        var project = await TaggedFolderAsync(Path.Join(root, "projects"), ArtifactNames.Slug(at.ProjectName, fallback: "project"), "p", at.ProjectId.ToString("N"), "_project.json",
            new JsonObject { ["id"] = at.ProjectId.ToString("N"), ["name"] = at.ProjectName, ["created"] = _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture) },
            cancellationToken);
        var workflow = Tag(at.WorkflowId, ArtifactNames.MaxWorkflowLength);
        var node = await TaggedFolderAsync(Path.Join(root, "projects", project, workflow), ArtifactNames.Slug(at.NodeLabel, fallback: "widget"), "n", at.NodeId, "_widget.json",
            new JsonObject { ["id"] = at.NodeId, ["type"] = at.WidgetType, ["version"] = at.WidgetVersion, ["label"] = at.NodeLabel },
            cancellationToken);
        var folder = $"projects/{project}/{workflow}/{node}";
        _nodeFolders[key] = folder;
        return folder;
    }

    // A slug of an id when it is already one and short enough, else the id's hash, so different ids never share a name.
    private static string Tag(string id, int length)
    {
        var slug = ArtifactNames.Slug(id, length, fallback: string.Empty);
        return slug == id ? slug : ArtifactHash.Short(ArtifactHash.OfText(id));
    }

    // "<slug>--<letter><tag>" under a parent: an existing folder with the tag and the same id in its marker file, else a
    // new one; a tag that clashes with another id's folder takes the full id.
    private static async Task<string> TaggedFolderAsync(string parent, string slug, string letter, string id, string marker, JsonObject meta, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(parent);
        foreach (var tag in new[] { letter + (letter == "p" ? id[..8] : Tag(id, 16)), letter + ArtifactHash.OfText(id)[..32] })
        {
            var existing = Directory.EnumerateDirectories(parent, "*--" + tag).Select(Path.GetFileName).FirstOrDefault();
            var name = existing ?? $"{slug}--{tag}";
            var markerPath = Path.Join(parent, name, marker);
            if (File.Exists(markerPath))
            {
                if (MarkerId(markerPath) == id)
                {
                    return name;
                }

                continue;
            }

            Directory.CreateDirectory(Path.Join(parent, name));
            await WriteJsonAsync(markerPath, meta, cancellationToken);
            return name;
        }

        throw new IOException("No folder name is free for this artifact folder.");
    }

    private static string? MarkerId(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path))?["id"]?.GetValue<string>();
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    // Writes the node folder's _index.json and its "current" pointers in _widget.json.
    private async Task WriteFolderFilesAsync(NeuRailDbContext db, ArtifactLocation at, string nodeFolder, ArtifactRecord latest, CancellationToken cancellationToken)
    {
        var gate = FolderLocks.GetOrAdd(FullPath(at.WorkspaceId, nodeFolder), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            await WriteIndexAsync(db, at.WorkspaceId, at.ProjectId, at.WorkflowId, at.NodeId, nodeFolder, cancellationToken);
            var widgetPath = FullPath(at.WorkspaceId, nodeFolder + "/_widget.json");
            var widget = (File.Exists(widgetPath) ? JsonNode.Parse(await File.ReadAllTextAsync(widgetPath, cancellationToken)) as JsonObject : null) ?? [];
            widget["id"] = at.NodeId;
            widget["type"] = at.WidgetType;
            widget["version"] = at.WidgetVersion;
            widget["label"] = at.NodeLabel;
            widget["definitionHash"] = at.DefinitionHash;
            var current = widget["current"] as JsonObject ?? [];
            var path = current[string.Empty] as JsonObject ?? [];
            path[$"{ArtifactNames.FolderName(latest.Folder)}/{latest.Kind}/{latest.Subject}{(latest.Qualifier is null ? string.Empty : "--" + latest.Qualifier)}"] = latest.Id.ToString("N");
            current[string.Empty] = path.DeepClone();
            widget["current"] = current.DeepClone();
            await WriteJsonAsync(widgetPath, widget, cancellationToken);
        }
        catch (JsonException)
        {
            // A damaged _widget.json by hand: the catalog stays the truth; the next write starts it again.
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task WriteOnceAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (File.Exists(path) && new FileInfo(path).Length == content.Length)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = Path.Join(Path.GetFullPath(Path.Join(_storage.DataDirectory, "tmp")), "artifact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        await File.WriteAllBytesAsync(temp, content.ToArray(), cancellationToken);
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch (IOException)
        {
            File.Delete(temp);
            if (!File.Exists(path))
            {
                throw;
            }
        }
    }

    private static async Task WriteJsonAsync(string path, JsonNode content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content.ToJsonString(Indented), cancellationToken);
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Log messages of the artifact workspace (ids and kinds only, never content).</summary>
internal static partial class ArtifactLog
{
    [LoggerMessage(EventId = 4801, Level = LogLevel.Information, Message = "An artifact of kind {Kind} from widget {NodeId} wasn't kept: {Reason}")]
    public static partial void Declined(ILogger logger, string nodeId, string kind, string reason);

    [LoggerMessage(EventId = 4802, Level = LogLevel.Information, Message = "Artifact clean-up in workspace {WorkspaceId}: {Trashed} to the trash, {Deleted} deleted, {Evicted} over the quota")]
    public static partial void Swept(ILogger logger, Guid workspaceId, int trashed, int deleted, int evicted);

    [LoggerMessage(EventId = 4803, Level = LogLevel.Warning, Message = "Artifact clean-up in workspace {WorkspaceId} failed")]
    public static partial void SweepFailed(ILogger logger, Exception exception, Guid workspaceId);
}
