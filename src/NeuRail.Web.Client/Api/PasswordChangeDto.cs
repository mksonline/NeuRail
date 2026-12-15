namespace NeuRail.Web.Client.Api;

/// <summary>Changes the password, confirmed with the current one (R1.43).</summary>
/// <param name="CurrentPassword">The password now.</param>
/// <param name="NewPassword">The new password, 12 characters or more.</param>
public sealed record PasswordChangeDto(string CurrentPassword, string NewPassword);
