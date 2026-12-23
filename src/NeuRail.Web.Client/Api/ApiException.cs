namespace NeuRail.Web.Client.Api;

/// <summary>
/// A failed API call: the server's ProblemDetails message, the HTTP status, and the problems per field for validation
/// errors. A call that never reached the server has status <see cref="Unreachable"/>.
/// </summary>
public sealed class ApiException : Exception
{
    /// <summary>The status of a call that never got an answer (the server is down or the connection dropped).</summary>
    public const int Unreachable = 0;

    /// <summary>The status of a call made without a valid session, for example after the sign-in expired.</summary>
    public const int Unauthorized = 401;

    /// <summary>Creates the exception.</summary>
    /// <param name="message">A message for the user.</param>
    /// <param name="status">The HTTP status, or <see cref="Unreachable"/>.</param>
    /// <param name="errors">The problems per field, for validation errors.</param>
    /// <param name="innerException">The underlying failure, if any.</param>
    public ApiException(string message, int status, IReadOnlyDictionary<string, string[]>? errors = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Status = status;
        Errors = errors ?? new Dictionary<string, string[]>();
    }

    /// <summary>The HTTP status, or <see cref="Unreachable"/>.</summary>
    public int Status { get; }

    /// <summary>The problems per field, keyed by the field's id (for example <c>name</c>); empty for other errors.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>What went wrong in one text: the problems of every field, or the message.</summary>
    public string Explanation => Errors.Count > 0 ? string.Join(" ", Errors.SelectMany(problem => problem.Value)) : Message;
}
