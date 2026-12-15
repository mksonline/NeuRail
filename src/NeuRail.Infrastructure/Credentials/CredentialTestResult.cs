namespace NeuRail.Infrastructure.Credentials;

/// <summary>The outcome of a credential's Test button: whether the server answered, and what to do if not.</summary>
/// <param name="Succeeded">Whether the server answered as expected.</param>
/// <param name="Message">What happened, written for the user.</param>
/// <param name="Recommendation">What to do about a failure.</param>
public sealed record CredentialTestResult(bool Succeeded, string Message, string? Recommendation = null)
{
    /// <summary>Creates a successful result.</summary>
    /// <param name="message">What happened.</param>
    /// <returns>The result.</returns>
    public static CredentialTestResult Passed(string message) => new(true, message);

    /// <summary>Creates a failed result.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="recommendation">What to do about it.</param>
    /// <returns>The result.</returns>
    public static CredentialTestResult Failed(string message, string recommendation) => new(false, message, recommendation);
}
