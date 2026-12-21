namespace NeuRail.Web.Client.Api;

/// <summary>A project's name, description and category, to create or change it.</summary>
/// <param name="Name">The name, 1 to 100 characters.</param>
/// <param name="Description">An optional description, at most 2000 characters.</param>
/// <param name="Category">An optional category, at most 50 characters, such as "Demos".</param>
public sealed record ProjectInputDto(string Name, string? Description, string? Category = null);
