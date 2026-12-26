namespace NeuRail.Core.Services;

/// <summary>
/// The conversation a run belongs to, when the run panel's Chat tab started it: the message and the turns before it,
/// or the answer the person chose to pass on.
/// Widgets read it through <c>IWidgetContext.Services</c>; it isn't there for other runs.
/// </summary>
public interface IChatSession
{
    /// <summary>The message the user sent.</summary>
    string Message { get; }

    /// <summary>The earlier turns of the conversation, oldest first.</summary>
    IReadOnlyList<ChatTurn> History { get; }

    /// <summary>
    /// The answer the person chose with "Use this" (R10.12, DEC-173), which the Conversation passes on as it is, asking
    /// no model; <see langword="null"/> for a run that asks a question. The default is <see langword="null"/>, so a
    /// session written before it needs no change.
    /// </summary>
    Data.Answer? UseThis => null;
}

/// <summary>One turn of a conversation.</summary>
/// <param name="Question">What the user asked.</param>
/// <param name="Answer">What NeuRail answered.</param>
public sealed record ChatTurn(string Question, string Answer);
