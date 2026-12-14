namespace NeuRail.Infrastructure.Accounts;

/// <summary>
/// Thrown by <see cref="AccountCodeStore.IssueAsync(string, string, string?, CancellationToken)"/> when the account was sent a code for the purpose less than
/// <see cref="AccountCodeStore.MinInterval"/> ago, or <see cref="AccountCodeStore.MaxPerHour"/> this hour.
/// </summary>
public sealed class AccountCodeTooSoonException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AccountCodeTooSoonException()
        : base("A code was sent too recently.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message.</param>
    public AccountCodeTooSoonException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public AccountCodeTooSoonException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
