namespace Flowchemy.Web.Client.Api;

/// <summary>A tool's declared input or output (R1.37).</summary>
/// <param name="Name">Its name: a lowercase letter, then letters and digits, such as <c>text</c>.</param>
/// <param name="Description">What it holds.</param>
public sealed record ToolPortDto(string Name, string? Description = null);
