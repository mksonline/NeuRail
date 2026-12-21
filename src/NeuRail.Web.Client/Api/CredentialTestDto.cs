namespace NeuRail.Web.Client.Api;

/// <summary>The outcome of a credential's Test button.</summary>
/// <param name="Succeeded">Whether the server answered as expected.</param>
/// <param name="Message">What happened.</param>
/// <param name="Recommendation">What to do about a failure.</param>
public sealed record CredentialTestDto(bool Succeeded, string Message, string? Recommendation);
