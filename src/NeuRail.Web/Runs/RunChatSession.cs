using NeuRail.Core.Services;

namespace NeuRail.Web.Runs;

/// <summary>
/// The <see cref="IChatSession"/> of a run request: empty, unless the run came from the Chat tab, when the run endpoint
/// fills it before the run starts. One per request.
/// </summary>
public sealed class RunChatSession : IChatSession
{
    /// <inheritdoc />
    public string Message { get; private set; } = string.Empty;

    /// <inheritdoc />
    public IReadOnlyList<ChatTurn> History { get; private set; } = [];

    /// <summary>Sets the message and the turns before it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="history">The earlier turns, oldest first.</param>
    public void Start(string message, IReadOnlyList<ChatTurn> history)
    {
        Message = message;
        History = history;
    }
}
