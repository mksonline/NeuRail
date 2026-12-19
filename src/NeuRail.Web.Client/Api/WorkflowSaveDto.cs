using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>A save of a workflow from the editor (R1.14).</summary>
/// <param name="Version">The version the editor loaded or last saved; a different stored version answers 409.</param>
/// <param name="Document">The whole workflow; its id must match the address.</param>
public sealed record WorkflowSaveDto(int Version, WorkflowDocument Document);
