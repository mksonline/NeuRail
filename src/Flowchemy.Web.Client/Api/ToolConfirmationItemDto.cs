namespace Flowchemy.Web.Client.Api;

/// <summary>One tool a project confirms.</summary>
/// <param name="ToolId">The tool.</param>
/// <param name="ScriptHash">The hash the user read; a tool changed since is refused.</param>
public sealed record ToolConfirmationItemDto(Guid ToolId, string ScriptHash);
