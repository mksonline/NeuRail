namespace NeuRail.Core.Services;

/// <summary>
/// The conversation a run belongs to, when the run panel's Chat tab started it: the message and the turns before it.
/// Widgets read it through <c>IWidgetContext.Services</c>; it isn't there for other runs.
/// </summary>
public interface IChatSession
{
    /// <summary>The message the user sent.</summary>
    string Message { get; }

    /// <summary>The earlier turns of the conversation, oldest first.</summary>
    IReadOnlyList<ChatTurn> History { get; }
}

/// <summary>One turn of a conversation.</summary>
/// <param name="Question">What the user asked.</param>
/// <param name="Answer">What NeuRail answered.</param>
public sealed record ChatTurn(string Question, string Answer);
