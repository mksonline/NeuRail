namespace Flowchemy.Web.Client.Api;

/// <summary>A component on the Environment page.</summary>
/// <param name="Id">The id widgets name in <c>[Requires]</c>.</param>
/// <param name="Name">Its name.</param>
/// <param name="Purpose">What Flowchemy uses it for.</param>
/// <param name="Install">How to install it.</param>
/// <param name="Found">Whether the server has it.</param>
/// <param name="Version">Its version.</param>
/// <param name="Command">The command that answered, never a full path.</param>
/// <param name="Widgets">The widgets that declare it.</param>
/// <param name="Workflows">The workflows that depend on it, as "Project / Workflow".</param>
public sealed record EnvironmentComponentDto(
    string Id,
    string Name,
    string Purpose,
    string Install,
    bool Found,
    string? Version,
    string? Command,
    IReadOnlyList<string> Widgets,
    IReadOnlyList<string> Workflows);
