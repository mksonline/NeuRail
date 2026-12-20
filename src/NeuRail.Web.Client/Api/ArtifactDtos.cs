using NeuRail.Core.Artifacts;

namespace NeuRail.Web.Client.Api;

/// <summary>A kept artifact in the Artifacts view (spec §9, DEC-093).</summary>
/// <param name="Id">The catalog's id.</param>
/// <param name="Name">The id shown to people, such as <c>analysis/extract/facts/contract-a-txt@9f2c1a7b</c>.</param>
/// <param name="Hash">The SHA-256 of its bytes.</param>
/// <param name="Folder"><c>sources</c>, <c>inferences</c>, <c>renders</c> or <c>packages</c>.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="Subject">Its subject.</param>
/// <param name="Qualifier">Its variant, if any.</param>
/// <param name="MediaType">Its media type.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Sensitivity">The highest sensitivity of what it was made from, when known.</param>
/// <param name="WorkflowId">Its workflow.</param>
/// <param name="WidgetId">The widget that made it.</param>
/// <param name="CreatedAt">When it was made.</param>
/// <param name="LastUsedAt">When a step last used it.</param>
/// <param name="Pinned">Whether clean-up keeps it whatever happens.</param>
/// <param name="Runs">How many runs used it.</param>
/// <param name="LastRunId">The latest run that used it, or the run listed.</param>
/// <param name="LastRole">How that run used it: <c>read</c>, <c>reused</c> or <c>produced</c>.</param>
public sealed record ArtifactDto(
    string Id,
    string Name,
    string Hash,
    string Folder,
    string Kind,
    string Subject,
    string? Qualifier,
    string MediaType,
    long Size,
    string? Sensitivity,
    string WorkflowId,
    string WidgetId,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastUsedAt,
    bool Pinned,
    int Runs,
    string? LastRunId,
    string? LastRole);

/// <summary>A run that used a project's artifacts.</summary>
/// <param name="RunId">The run.</param>
/// <param name="At">When.</param>
/// <param name="Read">Artifacts it read.</param>
/// <param name="Reused">Artifacts it reused.</param>
/// <param name="Produced">Artifacts it made.</param>
public sealed record ArtifactRunDto(string RunId, DateTimeOffset At, int Read, int Reused, int Produced);

/// <summary>A project's artifacts (<c>GET /api/v1/projects/{id}/artifacts</c>).</summary>
/// <param name="Items">The artifacts, newest first (at most 500).</param>
/// <param name="Runs">The latest runs that used them, newest first.</param>
/// <param name="Counts">Kept artifacts per widget id, for the canvas cards.</param>
public sealed record ArtifactListDto(IReadOnlyList<ArtifactDto> Items, IReadOnlyList<ArtifactRunDto> Runs, IReadOnlyDictionary<string, int> Counts);

/// <summary>One use of an artifact by a step.</summary>
/// <param name="RunId">The run.</param>
/// <param name="StepId">The widget's id, with the frame item inside a frame.</param>
/// <param name="Role"><c>read</c>, <c>reused</c> or <c>produced</c>.</param>
/// <param name="At">When.</param>
public sealed record ArtifactUseDto(string RunId, string StepId, string Role, DateTimeOffset At);

/// <summary>An artifact with its versions and where it was used (<c>GET …/artifacts/{artifactId}</c>).</summary>
/// <param name="Artifact">The artifact.</param>
/// <param name="Producer">The widget type and version that made it.</param>
/// <param name="Versions">Its versions (same widget, folder, kind and subject), newest first, it included.</param>
/// <param name="Uses">Its latest uses, newest first.</param>
public sealed record ArtifactDetailDto(ArtifactDto Artifact, string Producer, IReadOnlyList<ArtifactDto> Versions, IReadOnlyList<ArtifactUseDto> Uses);

/// <summary>Pins or unpins an artifact.</summary>
/// <param name="Pinned">Whether clean-up keeps it.</param>
public sealed record ArtifactPinDto(bool Pinned);

/// <summary>Each widget's latest inferences (<c>GET /api/v1/projects/{id}/decisions</c>, spec §9).</summary>
/// <param name="Widgets">By widget.</param>
public sealed record DecisionsDto(IReadOnlyList<WidgetDecisionsDto> Widgets);

/// <summary>One widget's latest inferences.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="RunId">The run they come from, when known.</param>
/// <param name="At">When.</param>
/// <param name="Decisions">The inferences.</param>
public sealed record WidgetDecisionsDto(string WidgetId, string? RunId, DateTimeOffset? At, IReadOnlyList<DecisionDto> Decisions);

/// <summary>One inference with the artifact that keeps it.</summary>
/// <param name="ArtifactId">The inferences artifact.</param>
/// <param name="Masked">Whether its values are masked, because it was made from Confidential data.</param>
/// <param name="Inference">The inference.</param>
public sealed record DecisionDto(string ArtifactId, bool Masked, Inference Inference);

/// <summary>An artifact's preview in the browser.</summary>
/// <param name="MediaType">The artifact's media type.</param>
/// <param name="Text">Its text (JSON or plain text), when it is text.</param>
/// <param name="Bytes">Its bytes, for an image (PNG, JPEG or SVG, shown as an image, never inline).</param>
/// <param name="Problem">Why there is no preview, such as Confidential text or a large file.</param>
public sealed record ArtifactContentDto(string MediaType, string? Text = null, byte[]? Bytes = null, string? Problem = null);
