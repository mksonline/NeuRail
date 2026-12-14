namespace NeuRail.Web.Client.Api;

/// <summary>Asks for a 6-digit code to confirm the current email, or to move the account to another one (R1.44).</summary>
/// <param name="Email">The current email, to confirm it; or the new one, to change to it.</param>
/// <param name="CurrentPassword">The account's password; needed to move to another email, not to confirm the current one.</param>
public sealed record EmailCodeRequestDto(string Email, string? CurrentPassword = null);
