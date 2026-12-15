using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>A project's workflow as the editor loads it (R1.14).</summary>
/// <param name="Version">The stored version; send it back with the next save, which fails with 409 when it is stale.</param>
/// <param name="UpdatedAt">When the workflow last changed (UTC).</param>
/// <param name="Document">The workflow.</param>
public sealed record WorkflowDto(int Version, DateTime UpdatedAt, WorkflowDocument Document);
