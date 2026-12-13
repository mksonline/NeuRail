namespace Flowchemy.Web.Client.Api;

/// <summary>The tools a workflow names, to find the ones its project still has to confirm.</summary>
/// <param name="Names">The tool names.</param>
public sealed record ToolPendingDto(IReadOnlyList<string> Names);
