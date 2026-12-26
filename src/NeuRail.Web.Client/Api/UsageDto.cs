namespace NeuRail.Web.Client.Api;

/// <summary>Where a variable or API key is used: the projects whose saved workflows refer to it.</summary>
/// <param name="Projects">The projects' names, in name order.</param>
/// <param name="Assistants">For a credential of the vault, the assistants that name it (R10.2), in name order; otherwise none.</param>
public sealed record UsageDto(IReadOnlyList<string> Projects, IReadOnlyList<string>? Assistants = null);
