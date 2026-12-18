namespace NeuRail.Core.Expressions;

/// <summary>
/// An expression that can't be read or evaluated. The message says what is wrong in plain words and is safe to show:
/// it never contains a value the expression read.
/// </summary>
public sealed class ExpressionException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ExpressionException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What is wrong, in plain words.</param>
    public ExpressionException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">What is wrong, in plain words.</param>
    /// <param name="innerException">The cause.</param>
    public ExpressionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Where a reading problem is, as an index into the expression; -1 when not known.</summary>
    internal int Position { get; init; } = -1;
}
