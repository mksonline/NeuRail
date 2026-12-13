using Flowchemy.Core.Model;

namespace Flowchemy.Web.Client.Api;

/// <summary>A Check of the workflow open in the editor, unsaved changes included (R1.24, R1.58).</summary>
/// <param name="Document">The whole workflow; its id must match the address.</param>
public sealed record CheckRequestDto(WorkflowDocument Document);
