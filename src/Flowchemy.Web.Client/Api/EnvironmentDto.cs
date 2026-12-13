namespace Flowchemy.Web.Client.Api;

/// <summary>The administrator's Environment page (R1.54, DEC-051).</summary>
/// <param name="Platform">The operating system.</param>
/// <param name="Components">Each component Flowchemy can use, with its status.</param>
/// <param name="Tools">Whether tools can run.</param>
public sealed record EnvironmentDto(string Platform, IReadOnlyList<EnvironmentComponentDto> Components, ToolsStatusDto Tools);
