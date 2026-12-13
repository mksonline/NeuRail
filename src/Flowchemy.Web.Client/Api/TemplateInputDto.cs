namespace Flowchemy.Web.Client.Api;

/// <summary>Save as template (R1.42).</summary>
/// <param name="Title">The title, 1 to 100 characters.</param>
/// <param name="Description">An optional description, at most 500 characters.</param>
/// <param name="Category">An optional category, at most 50 characters.</param>
public sealed record TemplateInputDto(string Title, string? Description, string? Category);
