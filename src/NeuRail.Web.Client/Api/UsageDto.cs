namespace NeuRail.Web.Client.Api;

/// <summary>Where a variable or API key is used: the projects whose saved workflows refer to it.</summary>
/// <param name="Projects">The projects' names, in name order.</param>
public sealed record UsageDto(IReadOnlyList<string> Projects);
