namespace NeuRail.Infrastructure.Credentials;

/// <summary>The outcome of saving a credential: the saved credential, or what is wrong with the input.</summary>
/// <param name="Credential">The saved credential, when the input was valid.</param>
/// <param name="Problems">What is wrong with the input; empty when it was saved.</param>
public sealed record CredentialResult(CredentialSummary? Credential, IReadOnlyList<CredentialProblem> Problems)
{
    /// <summary>Creates the result of a successful save.</summary>
    /// <param name="credential">The saved credential.</param>
    /// <returns>The result.</returns>
    public static CredentialResult Saved(CredentialSummary credential) => new(credential, []);

    /// <summary>Creates the result of invalid input.</summary>
    /// <param name="problems">What is wrong.</param>
    /// <returns>The result.</returns>
    public static CredentialResult Invalid(IReadOnlyList<CredentialProblem> problems) => new(null, problems);
}
