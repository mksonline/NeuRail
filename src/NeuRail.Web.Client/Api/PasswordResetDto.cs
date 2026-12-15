namespace NeuRail.Web.Client.Api;

/// <summary>Changes the password, confirmed with a code sent to the confirmed email (R1.43).</summary>
/// <param name="Code">The 6-digit code; spaces and hyphens are ignored.</param>
/// <param name="NewPassword">The new password, 12 characters or more.</param>
public sealed record PasswordResetDto(string Code, string NewPassword);
