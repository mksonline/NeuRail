using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;

namespace NeuRail.Web.Client.Api;

/// <summary>A run of the workflow open in the editor, unsaved changes included (R1.29, R1.53).</summary>
/// <param name="Document">The whole workflow; its id must match the address.</param>
/// <param name="UseCache">Whether steps whose inputs and properties haven't changed reuse their cached outputs.</param>
/// <param name="TargetWidgetId">"Run this step": the widget to run again with what it depends on; <see langword="null"/> runs everything.</param>
/// <param name="Chat">The Chat tab's message and the conversation before it (R2.6); <see langword="null"/> for other runs.</param>
/// <param name="Inputs">
/// The run inputs the run panel asked for, by name, for the workflow's Variables widgets (R2.15); <see langword="null"/> when
/// there are none. Each name must be one a row asks for; at most <see cref="RunInput.MaxInputs"/>, each value at most
/// <see cref="RunInput.MaxValueLength"/> characters, with no references.
/// </param>
/// <param name="StopAtBreakpoints">
/// Whether the run pauses at its widgets' breakpoints so the editor can step it (DEC-081, owner decision Q4); runs
/// started elsewhere leave it off and never pause. A workflow without breakpoints never pauses either.
/// </param>
/// <param name="RunToHere">
/// With <paramref name="TargetWidgetId"/>: "Run to here" (DEC-091), so the target may come from the cache like any other
/// step; without it the target always runs ("Run this step").
/// </param>
/// <param name="UsePins">
/// Whether the run takes the workflow's pinned sample data (DEC-091): a widget whose linked outputs are all pinned doesn't
/// run. The editor's Use pins switch sets it; runs started elsewhere leave it off.
/// </param>
public sealed record RunRequestDto(
    WorkflowDocument Document,
    bool UseCache = true,
    string? TargetWidgetId = null,
    ChatRequestDto? Chat = null,
    IReadOnlyDictionary<string, string>? Inputs = null,
    bool StopAtBreakpoints = false,
    bool RunToHere = false,
    bool UsePins = false)
{
    /// <summary>
    /// The run mode the editor asks for (R3.20, DEC-089): <see cref="RunMode.Final"/> by default. The server honours a draft
    /// or a plan preview only for runs started in the editor; every other run is final.
    /// </summary>
    public RunMode Mode { get; init; }

    /// <summary>
    /// For a draft: which items to run, or <see langword="null"/> for the default share (<see cref="SampleOptions.Default"/>).
    /// Ignored for a final run.
    /// </summary>
    public SampleOptions? Sample { get; init; }
}

/// <summary>
/// A message from the run panel's Chat tab (R2.6): the run answers it, and the Conversation reads it through
/// <c>IChatSession</c>. With <see cref="UseThis"/> the run asks nothing: the Conversation passes that answer on (R10.12).
/// </summary>
/// <param name="Message">The message.</param>
/// <param name="History">The earlier turns, oldest first; the browser keeps them while the page is open.</param>
/// <param name="ConversationId">
/// The conversation the message belongs to. With Memory on (R2.7), the server remembers the answered turn under it;
/// with Memory off it is ignored.
/// </param>
public sealed record ChatRequestDto(string Message, IReadOnlyList<ChatTurn> History, Guid? ConversationId = null)
{
    /// <summary>The longest message.</summary>
    public const int MaxMessageLength = 4000;

    /// <summary>The most earlier turns a request carries.</summary>
    public const int MaxTurns = 20;

    /// <summary>The longest question or answer of an earlier turn.</summary>
    public const int MaxTurnLength = 8000;

    /// <summary>The longest answer passed on with <see cref="UseThis"/>.</summary>
    public const int MaxAnswerLength = 200_000;

    /// <summary>The most passages an answer passed on with <see cref="UseThis"/> cites: as many as a Conversation reads at most.</summary>
    public const int MaxCitations = 20;

    /// <summary>The longest passage of a citation passed on with <see cref="UseThis"/>.</summary>
    public const int MaxPassageLength = 20_000;

    /// <summary>The longest store name, path or location of a citation passed on with <see cref="UseThis"/>.</summary>
    public const int MaxCitationNameLength = 1000;

    /// <summary>
    /// The answer the person chose with "Use this" (R10.12, DEC-173): the Conversation gives it to what is linked after
    /// it, and no model is asked. <see cref="Message"/> is then the question it answered. <see langword="null"/> for a
    /// message to answer.
    /// </summary>
    public NeuRail.Core.Data.Answer? UseThis { get; init; }
}
