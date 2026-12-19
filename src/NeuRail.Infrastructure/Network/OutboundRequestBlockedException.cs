namespace NeuRail.Infrastructure.Network;

/// <summary>Thrown when the outbound request guard refuses to connect; its message is safe to show the user.</summary>
public sealed class OutboundRequestBlockedException : HttpRequestException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">Why the connection was refused, written for the user.</param>
    public OutboundRequestBlockedException(string message)
        : base(message)
    {
    }
}
