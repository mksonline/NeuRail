namespace NeuRail.Web.Client.Api;

/// <summary>Confirms the current email, or moves the account to a new one, with the code sent to that address.</summary>
/// <param name="Email">The address the code was sent to.</param>
/// <param name="Code">The 6-digit code; spaces and hyphens are ignored.</param>
public sealed record EmailChangeDto(string Email, string Code);
