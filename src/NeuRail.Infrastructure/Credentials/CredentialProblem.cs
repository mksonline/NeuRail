namespace NeuRail.Infrastructure.Credentials;

/// <summary>Something wrong with a credential the user entered.</summary>
/// <param name="Field">The field it concerns: <c>name</c>, <c>kind</c> or a field id.</param>
/// <param name="Message">What is wrong, written for the user.</param>
public sealed record CredentialProblem(string Field, string Message);
