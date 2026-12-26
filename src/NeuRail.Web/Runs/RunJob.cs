using System.Text.Json.Serialization;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Engine;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Runs;

/// <summary>
/// One accepted run (R8.8): the request as it was saved, the workflow it runs, and what a live run has while it waits
/// or runs: its event feed and the handle that stops it. Who asked and in which workspace come from the signed-in
/// caller when the request is accepted, never from the request's body; the worker uses these and nothing else (R8.9).
/// </summary>
internal sealed class RunJob : IDisposable
{
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lock = new();
    private bool _disposed;

    /// <summary>Makes the job of an accepted request.</summary>
    /// <param name="id">The run's id: its record's id, and the engine's run id in its 32-digit form.</param>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project that runs.</param>
    /// <param name="actor">Who started the run, read from the signed-in caller.</param>
    /// <param name="workflow">The workflow as it runs, read and checked like a save.</param>
    /// <param name="configuration">The project's Configuration when the request was accepted.</param>
    /// <param name="request">The options and inputs, as saved.</param>
    public RunJob(Guid id, Guid workspaceId, Guid projectId, RunActor actor, WorkflowDocument workflow, ProjectConfiguration? configuration, RunRequest request)
    {
        Id = id;
        WorkspaceId = workspaceId;
        ProjectId = projectId;
        Actor = actor;
        Workflow = workflow;
        Configuration = configuration;
        Request = request;
        Subject = new RunSubject(workflow, projectId, configuration);
        Stopping = _stopping.Token;
    }

    /// <summary>The run's id, and its record's.</summary>
    public Guid Id { get; }

    /// <summary>The run's id as the engine and the run's events carry it: 32 hex digits.</summary>
    public string RunId => Id.ToString("N");

    /// <summary>The workspace the run belongs to.</summary>
    public Guid WorkspaceId { get; }

    /// <summary>The project that runs.</summary>
    public Guid ProjectId { get; }

    /// <summary>Who started the run.</summary>
    public RunActor Actor { get; }

    /// <summary>The workflow as it runs.</summary>
    public WorkflowDocument Workflow { get; }

    /// <summary>The project's Configuration when the request was accepted.</summary>
    public ProjectConfiguration? Configuration { get; }

    /// <summary>The options and inputs, as saved.</summary>
    public RunRequest Request { get; }

    /// <summary>
    /// Whether the run holds, or needs before it starts, a place among the runs that may wait for a person (DEC-081,
    /// R8.17): it stops at breakpoints, a widget of it may ask before it acts, or it was paused by command. Changed
    /// only by the <see cref="RunQueue"/> once the run is held.
    /// </summary>
    public bool MayWait { get; set; }

    /// <summary>Where the run is in the queue. Changed only by the <see cref="RunQueue"/>.</summary>
    public RunPlace Place { get; set; }

    /// <summary>
    /// The handle that pauses, steps and continues the run and answers its questions, while its engine runs (R8.16);
    /// <see langword="null"/> before it starts, for a run refused by its checks, and once it is over.
    /// </summary>
    public RunControl? Control { get; private set; }

    /// <summary>
    /// The workflow as it runs now, with the edits taken at pauses (DEC-091), so the next edit builds on it and gets
    /// the checks the run got before it started.
    /// </summary>
    public RunSubject Subject { get; set; }

    /// <summary>When the request was accepted.</summary>
    public DateTime StartedAt { get; init; }

    /// <summary>The same moment on the clock that measures how long the run took.</summary>
    public long StartedTimestamp { get; init; }

    /// <summary>The run's events for whoever follows it.</summary>
    public RunFeed Feed { get; } = new();

    /// <summary>Cancelled when the run is stopped.</summary>
    public CancellationToken Stopping { get; }

    /// <summary>Whether the server, not the person, ended the run: it is stopping (R8.15).</summary>
    public bool Interrupted { get; private set; }

    /// <summary>Gives the run its control when its engine starts.</summary>
    /// <param name="control">The control.</param>
    public void Attach(RunControl control) => Control = control;

    /// <summary>Takes the run's control away when its engine is done: no command reaches a run that is over.</summary>
    public void Detach()
    {
        var control = Control;
        Control = null;
        control?.Dispose();
    }

    /// <summary>Stops the run (R8.11): a waiting run never starts, a running one ends as cancelled. Safe to call twice, or late.</summary>
    /// <param name="interrupted">Whether the server stops it because it is shutting down.</param>
    public void Stop(bool interrupted = false)
    {
        lock (_lock)
        {
            if (_disposed || _stopping.IsCancellationRequested)
            {
                return;
            }

            Interrupted = interrupted;
        }

        try
        {
            _stopping.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run ended between the check and the stop: there is nothing left to stop.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Detach();
        _stopping.Dispose();
    }
}

/// <summary>
/// What a run was asked to do, as it is saved with its record before anything runs (R8.8). The workflow is the run's
/// version, and who asked is on the record; neither is repeated here.
/// </summary>
/// <param name="UseCache">Whether unchanged steps may reuse cached results.</param>
/// <param name="TargetWidgetId">The one step to run, or none for the whole workflow.</param>
/// <param name="RunToHere">Whether the target's own cached result may be reused too (DEC-091).</param>
/// <param name="StopAtBreakpoints">Whether the run pauses at breakpoints.</param>
/// <param name="UsePins">Whether pinned sample data stands in for steps.</param>
/// <param name="Mode">The run mode asked for.</param>
/// <param name="Sample">The sample a plan preview runs on.</param>
/// <param name="Inputs">The run inputs the Variables widgets ask for.</param>
internal sealed record RunRequest(
    bool UseCache,
    string? TargetWidgetId,
    bool RunToHere,
    bool StopAtBreakpoints,
    bool UsePins,
    RunMode Mode,
    SampleOptions? Sample,
    IReadOnlyDictionary<string, string> Inputs)
{
    /// <summary>
    /// The Chat message and the conversation so far. They live in memory with the run and are never part of the saved
    /// request, so a conversation is remembered only where Memory is on (R2.7), whatever happens to the server while
    /// the run runs (security review M29).
    /// </summary>
    [JsonIgnore]
    public RunChat? Chat { get; init; }

    /// <summary>Whether the run answered a Chat message; stays once <see cref="Chat"/> is gone.</summary>
    public bool FromChat { get; init; }

    /// <summary>The request of an editor run.</summary>
    /// <param name="input">What the editor sent, already checked.</param>
    /// <returns>The request to save.</returns>
    public static RunRequest Of(RunRequestDto input) => new(
        input.UseCache,
        input.TargetWidgetId,
        input.RunToHere,
        input.StopAtBreakpoints,
        input.UsePins,
        input.Mode,
        input.Sample,
        input.Inputs ?? new Dictionary<string, string>())
    {
        Chat = input.Chat is { } chat ? new RunChat(chat.Message.Trim(), chat.History ?? [], chat.UseThis is null ? chat.ConversationId : null) { UseThis = chat.UseThis } : null,
        FromChat = input.Chat is not null,
    };
}

/// <summary>A run's Chat message, held in memory with its run and never saved with its request.</summary>
/// <param name="Message">The message.</param>
/// <param name="History">The conversation so far.</param>
/// <param name="ConversationId">The browser's conversation, when the turn may be remembered.</param>
internal sealed record RunChat(string Message, IReadOnlyList<ChatTurn> History, Guid? ConversationId)
{
    /// <summary>The answer the person chose to pass on (R10.12); such a run asks nothing and remembers no turn.</summary>
    public NeuRail.Core.Data.Answer? UseThis { get; init; }
}

/// <summary>What a run runs: its workflow as checked before the run or as edited at a pause, with its project (security review, Iteration 3 close).</summary>
/// <param name="Workflow">The workflow.</param>
/// <param name="ProjectId">The project that runs it.</param>
/// <param name="Configuration">The project's Configuration.</param>
internal sealed record RunSubject(WorkflowDocument Workflow, Guid ProjectId, ProjectConfiguration? Configuration);
