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

    /// <inheritdoc />
    public NeuRail.Core.Data.Answer? UseThis { get; private set; }

    /// <summary>Sets the message and the turns before it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="history">The earlier turns, oldest first.</param>
    public void Start(string message, IReadOnlyList<ChatTurn> history) => Start(message, history, null);

    /// <summary>Starts the session of a run that passes on an answer the person chose (R10.12), or asks a question.</summary>
    /// <param name="message">The message, or the question the chosen answer answered.</param>
    /// <param name="history">The earlier turns.</param>
    /// <param name="useThis">The chosen answer; <see langword="null"/> when the run asks.</param>
    public void Start(string message, IReadOnlyList<ChatTurn> history, NeuRail.Core.Data.Answer? useThis)
    {
        Message = message;
        History = history;
        UseThis = useThis;
    }
}
