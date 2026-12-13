namespace Flowchemy.Web.Client.Api;

/// <summary>A project's confirmation of tools as they are now (DEC-033).</summary>
/// <param name="Tools">Each tool with the hash the user read.</param>
public sealed record ToolConfirmationDto(IReadOnlyList<ToolConfirmationItemDto> Tools);
