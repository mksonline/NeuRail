namespace NeuRail.Web.Client.Api;

/// <summary>
/// Moves the account to another email without a code, only on a server that can't send email: the new address stays
/// unconfirmed until email is set up (R1.44).
/// </summary>
/// <param name="Email">The new address.</param>
/// <param name="CurrentPassword">The account's password.</param>
public sealed record EmailSetDto(string Email, string CurrentPassword);
