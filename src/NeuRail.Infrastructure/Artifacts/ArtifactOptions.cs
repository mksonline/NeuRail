namespace NeuRail.Infrastructure.Artifacts;

/// <summary>The artifact workspace's limits (configuration <c>Flowchemy:Artifacts</c>, DEC-092, spec §8 and §11).</summary>
public sealed class ArtifactOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Flowchemy:Artifacts";

    /// <summary>A workspace's quota in gigabytes (spec §8: 10 by default). Over it, the least recently used renders go first.</summary>
    public double QuotaGigabytes { get; set; } = 10;

    /// <summary>The largest artifact kept, in megabytes.</summary>
    public int MaxArtifactMegabytes { get; set; } = 256;

    /// <summary>How many days an artifact waits in the trash before it is deleted (spec §8: 7).</summary>
    public int TrashDays { get; set; } = 7;

    /// <summary>How many of each widget's latest runs keep what they used (spec §8: 20).</summary>
    public int KeepRuns { get; set; } = 20;

    /// <summary>How long a new or just used artifact is safe from clean-up, in minutes, so a run still going keeps its work.</summary>
    public int GraceMinutes { get; set; } = 60;

    /// <summary>The quota in bytes.</summary>
    public long QuotaBytes => (long)(Math.Max(0.001, QuotaGigabytes) * 1024 * 1024 * 1024);

    /// <summary>The largest artifact in bytes.</summary>
    public long MaxArtifactBytes => Math.Max(1, MaxArtifactMegabytes) * 1024L * 1024L;
}

/// <summary>
/// The widget node an artifact operation is about (DEC-092): its workspace, project, workflow and node, the labels its
/// folders are named after when first made, and its definition.
/// </summary>
/// <param name="WorkspaceId">The workspace; every catalog query is filtered by it.</param>
/// <param name="ProjectId">The project.</param>
/// <param name="ProjectName">The project's name (cosmetic folder slug).</param>
/// <param name="WorkflowId">The workflow.</param>
/// <param name="NodeId">The widget's id.</param>
/// <param name="NodeLabel">The widget's label (cosmetic folder slug).</param>
/// <param name="WidgetType">The widget's type id.</param>
/// <param name="WidgetVersion">The widget's version.</param>
/// <param name="DefinitionHash">The hash of the node's type, version and filled properties.</param>
public sealed record ArtifactLocation(
    Guid WorkspaceId, Guid ProjectId, string ProjectName, string WorkflowId, string NodeId, string NodeLabel, string WidgetType, int WidgetVersion, string DefinitionHash);

/// <summary>One use of an artifact by a step, as the catalog records it.</summary>
/// <param name="RunId">The run.</param>
/// <param name="StepId">The step.</param>
/// <param name="ArtifactId">The artifact.</param>
/// <param name="Role">How it was used: <c>read</c>, <c>reused</c> or <c>produced</c>.</param>
/// <param name="At">When.</param>
/// <param name="CallPath">Where the step ran from; empty for a project's own run.</param>
public sealed record ArtifactUseEntry(string RunId, string StepId, Guid ArtifactId, string Role, DateTimeOffset At, string CallPath = "");
