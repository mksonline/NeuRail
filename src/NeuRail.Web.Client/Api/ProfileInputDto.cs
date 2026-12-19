namespace NeuRail.Web.Client.Api;

/// <summary>The profile fields saved together on the Profile page (R1.44); the email changes through its own code.</summary>
/// <param name="FullName">The full name, at most 100 characters, or empty.</param>
/// <param name="PhoneNumber">The phone number, at most 32 digits, spaces and <c>+ ( ) -</c>, or empty.</param>
/// <param name="DateOfBirth">The date of birth, from 1900 to today, or none.</param>
public sealed record ProfileInputDto(string? FullName, string? PhoneNumber, DateOnly? DateOfBirth);
