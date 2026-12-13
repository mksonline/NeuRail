namespace Flowchemy.Web.Client.Api;

/// <summary>Sample input for the Tools page's Test run (R1.37).</summary>
/// <param name="Inputs">A value per declared input.</param>
public sealed record ToolTestDto(IReadOnlyDictionary<string, string>? Inputs);
