using NeuRail.Core.Validation;
using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>A project's workflow as the editor loads it (R1.14).</summary>
/// <param name="Version">The stored version; send it back with the next save, which fails with 409 when it is stale.</param>
/// <param name="UpdatedAt">When the workflow last changed (UTC).</param>
/// <param name="Document">The workflow.</param>
public sealed record WorkflowDto(int Version, DateTime UpdatedAt, WorkflowDocument Document)
{
    /// <summary>
    /// What opening upgraded (R4.17): one FCH3005 note per widget an older version of which was stored, saying what
    /// changed in the migration's own words. <see cref="Document"/> already holds the upgrade; the stored copy changes
    /// only when it is saved. Empty when nothing was upgraded.
    /// </summary>
    public IReadOnlyList<ValidationIssue> Upgrades { get; init; } = [];

    /// <summary>
    /// The agents the upgrade of older widgets made of their own model settings (DEC-172). They are the project's once
    /// the workflow is saved; until then the editor offers them beside the project's. Empty when nothing was made.
    /// </summary>
    public IReadOnlyList<AgentDefinition> Agents { get; init; } = [];
}
