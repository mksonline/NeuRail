using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Editor;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>The page's runs: starting, following, controlling and answering them, their pins and their artifacts.</summary>
public sealed partial class ProjectPage
{
    // Whether Cancel was pressed before the run's id arrived: the stop goes out with the run's first event.
    private bool _stopWhenStarted;

    // Cancel stops the run on the server (R8.11): closing its stream no longer does (R8.10). The run's own stream
    // then reports its end. Until the run's stream has opened there is no id to stop yet, so the stop waits for it.
    private async Task CancelRunAsync()
    {
        if (Session is not { Run.IsRunning: true } session)
        {
            return;
        }

        if (session.Run.RunId is not { } runId)
        {
            _stopWhenStarted = true;
            return;
        }

        try
        {
            if (await Editor.ControlRunAsync(runId, RunCommand.Stop, PageToken))
            {
                return;
            }
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }
        catch (OperationCanceledException)
        {
            // The page is closing.
        }

        // The run is over or can't be reached: stop following it here.
        _run?.Cancel();
    }

    // The run inputs given last, offered again in the next run's dialog.
    private Dictionary<string, string>? _runInputs;

    /// <summary>
    /// Runs the workflow as it is on the canvas and feeds the Step Inspector as the events arrive. "Run this step"
    /// (<paramref name="target"/>) always reuses the cached steps before it; "Run to here" (DEC-091) may reuse the target's too.
    /// </summary>
    private Task RunWorkflowAsync(string? target) => RunWorkflowAsync(target, null);

    // A Chat tab message (R2.6): one run, with the conversation so far; its answer, or why there is none, joins the conversation.
    private async Task ChatAsync(string message)
    {
        if (Session is not { } session || session.Run.IsRunning)
        {
            return;
        }

        await RunWorkflowAsync(null, new ChatRequestDto(message, session.Chat.History, session.Chat.Id));
        var answer = session.Run.LastAnswer;
        var failure = session.Run.Steps.Values.FirstOrDefault(step => step.Status == StepStatus.Failed)?.Message
            ?? session.Run.Issues.FirstOrDefault()?.Message
            ?? "No Conversation answered. Check that its Question isn't linked and that a Hub is linked to it.";
        session.Chat.Add(new ChatEntry(message, answer?.WidgetId, answer?.Answer, answer is null ? failure : null));
        _inspectorTab = StepInspector.ChatTab;
    }

    // Use this (R10.12): one run that asks nothing. The Conversation passes the chosen answer on, and what is linked
    // after it runs; the terminal shows it.
    private async Task UseThisAsync(ChatEntry entry)
    {
        if (Session is not { } session || session.Run.IsRunning || entry.Answer is not { } answer)
        {
            return;
        }

        var question = entry.Question.Length <= ChatRequestDto.MaxMessageLength ? entry.Question : entry.Question[..ChatRequestDto.MaxMessageLength];
        await RunWorkflowAsync(null, new ChatRequestDto(question, [], null) { UseThis = answer });
    }

    // "Render final" after a draft (R3.20): the same run in final mode, once; the mode menu's pick stays.
    private Task RenderFinalAsync() => RunWorkflowAsync(null, null, mode: RunMode.Final);

    private async Task RunWorkflowAsync(string? target, ChatRequestDto? chat, Dictionary<string, string>? inputs = null, bool runToHere = false, RunMode? mode = null)
    {
        if (Session is not { } session || session.Run.IsRunning)
        {
            return;
        }

        // The run inputs of Variables are asked for before each run (R2.18); a Chat message reuses the last ones.
        if (inputs is null && session.Model.RunInputs() is { Count: > 0 } declared)
        {
            inputs = chat is not null && _runInputs is not null
                ? _runInputs
                : await RunInputsDialog.ShowAsync(Dialogs, declared, _runInputs ?? new Dictionary<string, string>());
            if (inputs is null)
            {
                return;
            }

            _runInputs = inputs;
        }

        var token = FollowToken();
        session.Run.Start(target);
        _inspectorTab = chat is { UseThis: null } ? StepInspector.ChatTab : target is null ? 0 : StepInspector.StepTab;
        var confirmTools = await FollowRunAsync(
            session,
            () =>
            {
                session.RunDocument = session.Model.ToDocument();
                var request = new RunRequestDto(session.RunDocument, _useCache || target is not null, target, chat, inputs)
                {
                    // Runs started here pause at breakpoints while the switch is on (DEC-081, Q4).
                    StopAtBreakpoints = _stopAtBreakpoints && session.Model.HasBreakpoints,
                    RunToHere = runToHere && target is not null,
                    UsePins = session.UsePins && session.Pins.Count > 0,
                    Mode = mode ?? session.RunMode,
                };
                return Editor.RunWorkflowAsync(Id, request, token, accepted => Accept(session, accepted.RunId, accepted.Waits));
            },
            runId: null,
            token);

        // The project hasn't confirmed a tool as it is now (DEC-033): show its script, and run again once confirmed.
        if (confirmTools && await ToolConfirmDialog.ConfirmAsync(Dialogs, Api, Id, ToolNames(session), PageToken))
        {
            await RunWorkflowAsync(target, chat, inputs, runToHere, mode);
        }
    }

    // The token of the run this page follows; cancelling it only stops following (R8.10).
    private CancellationToken FollowToken()
    {
        // Whoever still follows on the old token stops reading: it would hold one of the run's reader places.
        _run?.Cancel();
        _run?.Dispose();
        _run = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
        _stopWhenStarted = false;
        return _run.Token;
    }

    // The run's stream opened: its id is known before its first event, so Cancel reaches a run that still waits its
    // turn (R8.17), and the panel says what it waits for.
    private void Accept(EditorSession session, string runId, string? waits)
    {
        session.Run.Accepted(runId, waits);
        if (_stopWhenStarted)
        {
            _stopWhenStarted = false;
            _ = CancelRunAsync();
        }

        StateHasChanged();
    }

    // After a reload (R8.13): the user's own run of this workflow that still waits or runs is found and followed from
    // its first event, so the terminal catches up and goes on. Nothing is asked of a run that isn't there.
    private async Task FollowActiveRunAsync(EditorSession session)
    {
        try
        {
            // A run that ended, opened from Executions (?run=), stays on the page: a live run of the caller's doesn't take its place.
            if (session.Run.Stored is { Stage: not (RunStage.Queued or RunStage.Running) })
            {
                return;
            }

            if (await Editor.GetActiveRunAsync(Id, WorkflowId, PageToken) is not { } active || session != Session || session.Run.IsRunning)
            {
                return;
            }

            var token = FollowToken();
            session.Run.Start(active.TargetWidgetId);
            session.Run.Accepted(active.RunId, active.Waits);
            session.RunDocument = session.Model.ToDocument();
            _inspectorOpen = true;
            await FollowRunAsync(session, () => Editor.FollowRunAsync(active.RunId, 0, token), active.RunId, token);
            await InvokeAsync(StateHasChanged);
        }
        catch (ApiException)
        {
            // The page's own calls say when the server can't be reached or the user was signed out.
        }
        catch (OperationCanceledException)
        {
            // The page is closing; the run goes on without it.
        }
    }

    // Feeds the Step Inspector from a run's events to the run's end, taking a lost stream up again where it broke
    // (R8.13). Says whether the run stopped on a tool the project hasn't confirmed.
    private async Task<bool> FollowRunAsync(EditorSession session, Func<IAsyncEnumerable<RunEvent>> start, string? runId, CancellationToken token)
    {
        var confirmTools = false;
        try
        {
            await foreach (var runEvent in RunFollower.FollowAsync(Editor, start(), runId, RunFollower.DefaultWait, token))
            {
                session.Run.Apply(runEvent);
                if (_stopWhenStarted && session.Run.RunId is not null)
                {
                    _stopWhenStarted = false;
                    await CancelRunAsync();
                }

                confirmTools |= runEvent is RunCompleted completed && completed.Issues.Any(issue => issue.Code == IssueCodes.ToolNotConfirmed);
                StateHasChanged();
            }

            session.Run.Stop("The connection closed before the run finished. Run it again.");
        }
        catch (OperationCanceledException)
        {
            session.Run.Stop(null);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            session.Run.Stop("You were signed out.");
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            session.Run.Stop(exception.Errors.Values.SelectMany(messages => messages).FirstOrDefault() ?? exception.Message);
        }

        // Every run is stored (R1.41): offer it for comparing.
        await LoadHistoryAsync();

        // The cards' artifact badges and the Artifacts and Decisions tabs read the run's artifacts (R3.17).
        await LoadArtifactCountsAsync(session, ranAgain: true);
        return confirmTools;
    }

    // Pauses the run, or steps, continues or stops the paused one; the run's stream reports a pause and its end, so
    // nothing changes here. A command the run can't take says why.
    private async Task ControlRunAsync(RunCommand command)
    {
        if (Session is not { Run.RunId: { } runId } session)
        {
            return;
        }

        try
        {
            if (command == RunCommand.Continue && session.PausedEdits is { } edits && session.Run.Paused is { WidgetId: var widgetId })
            {
                await ContinueWithEditsAsync(session, runId, widgetId, (System.Text.Json.Nodes.JsonObject)edits.DeepClone());
                return;
            }

            if (!await Editor.ControlRunAsync(runId, command, PageToken) && command == RunCommand.Pause)
            {
                Snackbar.Add("The run can't be paused now: it has moved on, or you have as many runs waiting for you as you may.", Severity.Info);
            }
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }
    }

    // Answers what a widget asks before it acts (R7.7); the run's stream reports the answer it took.
    private async Task<bool> AnswerApprovalAsync(ApprovalRequested asked, bool allow)
    {
        if (Session?.Run.RunId is not { } runId)
        {
            return false;
        }

        try
        {
            if (await Editor.AnswerApprovalAsync(runId, asked.Id, allow, PageToken))
            {
                return true;
            }

            Snackbar.Add("The run no longer waits for this answer.", Severity.Info);
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }

        return false;
    }

    // The workflow's pinned sample data (DEC-091); without it the editor works as before.
    private async Task LoadPinsAsync(EditorSession session)
    {
        try
        {
            session.SetPins(await Editor.GetPinsAsync(Id, WorkflowId, PageToken));
            await InvokeAsync(StateHasChanged);
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            // Pins are optional: the runs simply don't use any.
        }
        catch (OperationCanceledException)
        {
            // The page closed.
        }
    }

    // The artifacts each widget keeps (R3.17): the cards' badges; a run also has the Artifacts and Decisions tabs read again.
    private async Task LoadArtifactCountsAsync(EditorSession session, bool ranAgain)
    {
        try
        {
            var listing = await Editor.GetArtifactsAsync(Id, WorkflowId, null, null, PageToken);
            session.SetArtifactCounts(listing.Counts, ranAgain);
            await InvokeAsync(StateHasChanged);
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            // The badges are optional: the cards show none.
        }
        catch (OperationCanceledException)
        {
            // The page closed.
        }
    }

    // A card's badge or a terminal line opens the Artifacts tab, filtered to a widget or with an artifact selected.
    private async Task ShowArtifactsAsync(string? widgetId, string? artifactId)
    {
        if (Session is not { } session)
        {
            return;
        }

        session.ArtifactsWidget = widgetId;
        session.ArtifactsSelect = artifactId;
        _inspectorOpen = true;
        _inspectorTab = StepInspector.ArtifactsTab;
        session.SetArtifactCounts(session.ArtifactCounts);
        await InvokeAsync(StateHasChanged);
    }

    // Continue with my edits (DEC-091): the paused widget runs with its edited properties; refused ones keep the run paused.
    private async Task ContinueWithEditsAsync(EditorSession session, string runId, string widgetId, System.Text.Json.Nodes.JsonObject properties)
    {
        var node = session.Model.Find(widgetId);
        var names = session.PausedEditIds()
            .Select(id => node?.Descriptor?.Properties.FirstOrDefault(property => property.Id == id)?.Label ?? id)
            .ToList();
        var refused = await Editor.ContinueWithEditsAsync(runId, properties, PageToken);
        if (refused is null)
        {
            session.AcceptEdits(widgetId, properties);
            session.Run.Note(widgetId, $"✎ Continued with your edits to {node?.DisplayName ?? widgetId} ({string.Join(", ", names)}).");
        }
        else if (refused.Count > 0)
        {
            Snackbar.Add($"The run is still paused: {string.Join(" ", refused)}", Severity.Warning);
        }
    }
}
