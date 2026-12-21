namespace NeuRail.Web.Client.Api;

/// <summary>A new user name (R1.43): 3 to 64 ASCII letters, digits, dots, hyphens or underscores.</summary>
/// <param name="UserName">The new user name.</param>
/// <param name="CurrentPassword">The account's password.</param>
public sealed record UserNameChangeDto(string UserName, string CurrentPassword);
