namespace Flowchemy.Web.Client.Api;

/// <summary>How a Test run ended.</summary>
/// <param name="Succeeded">Whether the script succeeded.</param>
/// <param name="Outputs">Its outputs by declared name, API key values hidden.</param>
/// <param name="Message">Why it failed.</param>
/// <param name="Recommendation">What to do about it.</param>
public sealed record ToolTestResultDto(bool Succeeded, IReadOnlyDictionary<string, string> Outputs, string? Message, string? Recommendation);
