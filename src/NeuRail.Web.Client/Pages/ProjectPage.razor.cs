using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Editor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// A project's page as the owner's design shows it (Q10, R1.24): a full-window editor with its own top bar (the way
/// back, the name with its rename pencil, the save state, Save and the project settings menu) above the workflow
/// editor (M4): the canvas with the round + for the widget panel, Check, the run button and the canvas controls. Save
/// (or Ctrl+S) sends the workflow with the version it was loaded at; a save from another tab or device in between is
/// reported with a way to reload (R1.14). Leaving with unsaved changes asks first.
/// </summary>
public sealed partial class ProjectPage : IDisposable
{
    private const int PickerPageSize = 100;
    private const int PickerPages = 10;

    // The settings menu, rendered with the project: its items are the only way to reach FilesAsync and DeleteAsync.
    private MudMenu? _settingsMenu;
    private WorkflowCanvas? _canvas;
    private int _version;
    private bool _saving;
    private bool _conflict;
    private bool _panelOpen;
    private bool _leaving;
    private bool _inspectorOpen;
    private bool _useCache = true;
    private bool _stopAtBreakpoints = true;
    private int _inspectorTab;
    private CancellationTokenSource? _run;
    private LiveCheck? _liveCheck;
    private bool _checking;
    private IReadOnlyList<RunSummaryDto> _history = [];

    /// <summary>The project id, from the address.</summary>
    [Parameter]
    public Guid Id { get; set; }

    /// <summary>A stored run to show in the Step Inspector, from Executions (R1.41).</summary>
    [SupplyParameterFromQuery(Name = "run")]
    public Guid? RunId { get; set; }

    /// <summary>A stored run to compare it with (R1.58).</summary>
    [SupplyParameterFromQuery(Name = "compare")]
    public Guid? CompareId { get; set; }

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    [Inject]
    private LiveCheckSettings LiveCheckSettings { get; set; } = default!;

    private ProjectDto? Project { get; set; }

    private EditorSession? Session { get; set; }

    private WidgetPanelMode PanelMode => Preferences.Current.WidgetPanel;

    private bool CanSave => Session is { Model.IsDirty: true } && !_saving && !_conflict && !Busy;

    private string SaveState => Session switch
    {
        null => string.Empty,
        _ when _saving => "Saving…",
        _ when _conflict => "Not saved",
        { Model.IsDirty: true } => "Unsaved changes",
        _ => "All changes saved",
    };

    private string ExportUrl => $"api/v1/projects/{Id}/export";

    private string SaveStateClass => Session?.Model.IsDirty == true ? "save-state dirty" : "save-state mud-text-secondary";

    /// <summary>Stops listening to the editor and cancels pending calls.</summary>
    public new void Dispose()
    {
        if (Session is not null)
        {
            Session.Model.Changed -= OnEdited;
            Session.RunToHere = null;
            Session.AnswerApproval = null;
        }

        _liveCheck?.Dispose();
        _run?.Cancel();
        _run?.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        var project = Api.GetProjectAsync(Id, PageToken);
        var widgets = Editor.GetWidgetsAsync(PageToken);
        var workflow = Editor.GetWorkflowAsync(Id, WorkflowDocument.MainId, PageToken);
        Project = await project;
        var model = new EditorModel(await widgets) { DefaultAssistant = Project.Configuration?.DefaultAssistant };
        var loaded = await workflow;
        model.Load(loaded.Document, upgraded: loaded.Upgrades.Count > 0);
        _version = loaded.Version;
        _conflict = false;
        if (Session is not null)
        {
            Session.Model.Changed -= OnEdited;
            if (Session.ProjectId != Id)
            {
                // Another project opened in this page: the last one's run is no longer followed here (it goes on, R8.10), and its results go with its session.
                _run?.Cancel();
            }
        }

        Session = new EditorSession(model, Id) { View = Preferences.Current.EditorView, ProjectName = Project.Name };
        Session.RunToHere = target => RunWorkflowAsync(target, null, runToHere: true);
        Session.AnswerApproval = AnswerApprovalAsync;
        model.Changed += OnEdited;
        if (loaded.Upgrades.Count > 0)
        {
            // No version change is silent (R4.17): the cards and the terminal say what changed; Save keeps it.
            Session.SetUpgrades(loaded.Upgrades);
            Snackbar.Add(UpgradeNotice(loaded.Upgrades.Count), Severity.Info);
        }

        // The live check (R4.12): the server's issues reach the cards a moment after each edit, and once on opening.
        _liveCheck?.Dispose();
        var checkedSession = Session;
        _liveCheck = new LiveCheck(checkedSession, (document, token) => Editor.CheckWorkflowAsync(checkedSession.ProjectId, new CheckRequestDto(document), token), LiveCheckSettings);
        _liveCheck.Checked += OnEdited;
        _liveCheck.Schedule();
        _panelOpen = model.Nodes.Count == 0 || PanelMode == WidgetPanelMode.Docked;
        _ = LoadResourcesAsync(Session);
        _ = LoadPinsAsync(Session);
        Session.ShowArtifacts = ShowArtifactsAsync;
        _ = LoadArtifactCountsAsync(Session, ranAgain: false);
        await RestoreChatAsync(Session);
        await ShowStoredRunsAsync(Session);
        _ = FollowActiveRunAsync(Session);
    }

    // Memory (R2.7): with it on, the Chat tab reopens this project's latest remembered chat; without it, nothing is asked.
    private async Task RestoreChatAsync(EditorSession session)
    {
        if (!Preferences.Current.RememberChats)
        {
            return;
        }

        try
        {
            if ((await Api.GetConversationsAsync(Id, PageToken)).FirstOrDefault() is { } latest)
            {
                var conversation = await Api.GetConversationAsync(latest.Id, PageToken);
                session.Chat.Restore(conversation.Id, conversation.Turns.Select(turn => new ChatEntry(turn.Question, turn.WidgetId, turn.Answer, null)));
            }
        }
        catch (ApiException)
        {
            // The chat starts empty; the next message still joins a new remembered chat.
        }
    }

    // Executions opens a run here (?run=), or two runs to compare (?run=&compare=): the Step Inspector shows them.
    private async Task ShowStoredRunsAsync(EditorSession session)
    {
        if (RunId is not { } runId)
        {
            return;
        }

        try
        {
            session.Run.Show(await Api.GetRunAsync(runId, PageToken));
            if (CompareId is { } compareId)
            {
                session.CompareWith(await Api.GetRunAsync(compareId, PageToken));
            }

            _inspectorOpen = true;
            _inspectorTab = session.Compare is null ? 0 : StepInspector.CompareTab;
            await LoadHistoryAsync();
        }
        catch (ApiException exception) when (exception.Status == 404)
        {
            Snackbar.Add("That run was deleted.", Severity.Warning);
        }
    }

    // The workflow's stored runs, for "Compare with"; the inspector works without them.
    private async Task LoadHistoryAsync()
    {
        try
        {
            _history = (await Api.GetRunsAsync(Id, WorkflowDocument.MainId, null, 1, 20, PageToken)).Items;
        }
        catch (ApiException)
        {
            _history = [];
        }
    }

    private async Task CompareAsync(Guid? runId)
    {
        if (Session is not { } session)
        {
            return;
        }

        try
        {
            session.CompareWith(runId is { } id ? await Api.GetRunAsync(id, PageToken) : null);
            _inspectorTab = session.Compare is null ? 0 : StepInspector.CompareTab;
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Status == 404 ? "That run was deleted." : exception.Message, Severity.Warning);
        }
    }

    /// <summary>
    /// Check (R1.24, R1.58): the server checks the workflow as it is on the canvas, as a run would, without running it,
    /// and the Step Inspector's Issues tab shows what it found with the cost estimate.
    /// </summary>
    private async Task CheckAsync()
    {
        if (Session is not { } session || _checking)
        {
            return;
        }

        _checking = true;
        try
        {
            session.SetCheck(await Editor.CheckWorkflowAsync(Id, new CheckRequestDto(session.Model.ToDocument()), PageToken));
            _inspectorOpen = true;
            _inspectorTab = StepInspector.IssuesTab;
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Errors.Values.SelectMany(messages => messages).FirstOrDefault() ?? exception.Message, Severity.Error);
        }
        finally
        {
            _checking = false;
        }
    }

    // Save as template (R1.42): the saved workflow becomes a workspace template; unsaved changes are saved first.
    private async Task SaveAsTemplateAsync()
    {
        if (Project is null || Session is null)
        {
            return;
        }

        await CloseSettingsMenuAsync();

        if (Session.Model.IsDirty)
        {
            await SaveAsync();
            if (Session.Model.IsDirty)
            {
                return;
            }
        }

        var input = await ProjectDialog.ShowAsync(
            Dialogs, "Save as template", "Save template", new ProjectInputDto(Project.Name, Project.Description, Project.Category), 500,
            "Pick one in use or type a new one. Shown on the template's tile in the Marketplace, and found by search.");
        if (input is null)
        {
            return;
        }

        try
        {
            var saved = await Api.SaveTemplateAsync(Id, new TemplateInputDto(input.Name, input.Description, input.Category), PageToken);
            Snackbar.Add($"Saved \"{saved.Title}\" to the Marketplace.", Severity.Success);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Errors.Values.SelectMany(messages => messages).FirstOrDefault() ?? exception.Message, Severity.Error);
        }
    }

    /// <inheritdoc />
    protected override string MessageFor(ApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Status switch
        {
            404 when Project is null => "This project doesn't exist, or it was deleted.",
            404 => "This project no longer exists. Go back to Projects.",
            _ => exception.Message,
        };
    }

    // The pickers' names: credentials, files, variables, API keys, stores and ontologies. The editor works without them, so a
    // failure only leaves the pickers empty.
    private async Task LoadResourcesAsync(EditorSession session)
    {
        try
        {
            var credentials = Api.GetCredentialsAsync(PageToken);
            var files = Api.GetFilesAsync(Id, PageToken);
            var variables = AllAsync(async page => (await Api.GetVariablesAsync(null, page, PickerPageSize, PageToken)).Items.Select(item => item.Name), PageToken);
            var keys = AllAsync(async page => (await Api.GetApiKeysAsync(null, page, PickerPageSize, PageToken)).Items.Select(item => item.Name), PageToken);
            var stores = AllAsync<DocumentStoreDto>(async page => (await Api.GetDocumentStoresAsync(null, page, PickerPageSize, PageToken)).Items, PageToken);
            var ontologies = AllAsync<OntologySummaryDto>(async page => (await Ontologies.GetOntologiesAsync(null, page, PickerPageSize, PageToken)).Items, PageToken);
            var assistants = AllAsync(async page => (await Api.GetAssistantsAsync(null, page, PickerPageSize, PageToken)).Items.Select(item => item.Name), PageToken);
            session.SetStores(await stores);
            session.SetDatabaseCredentials((await credentials).Where(credential => credential.IsDatabase).Select(credential => credential.Name));
            session.SetResources(
                [.. (await credentials).Select(credential => credential.Name)],
                await files,
                WorkspaceNames.Of(await variables, await keys, [.. (await stores).Select(store => store.Name)], [.. (await ontologies).Select(ontology => ontology.Name)]).WithProject(Project?.Configuration));
            session.SetOntologies(await ontologies);
            session.SetAssistants(await assistants);
            session.SetTools(await Api.GetToolsAsync(PageToken));
            await InvokeAsync(StateHasChanged);
        }
        catch (ApiException)
        {
            // The pickers stay empty; the editor still works.
        }
        catch (OperationCanceledException)
        {
            // The page went away.
        }
    }

    private static async Task<List<T>> AllAsync<T>(Func<int, Task<IEnumerable<T>>> page, CancellationToken cancellationToken)
    {
        var names = new List<T>();
        for (var number = 1; number <= PickerPages && !cancellationToken.IsCancellationRequested; number++)
        {
            var items = (await page(number)).ToList();
            names.AddRange(items);
            if (items.Count < PickerPageSize)
            {
                break;
            }
        }

        return names;
    }

    private void OnEdited() => _ = InvokeAsync(StateHasChanged);

    // The project's Configuration (R1.24): its limits and allowed resources, checked before every run.
    private async Task ConfigureAsync()
    {
        if (Project is null || Session is null)
        {
            return;
        }

        if (await ProjectConfigurationDialog.ShowAsync(Dialogs, Project, Session.Credentials, Session.Assistants, [.. Session.Names.Stores]) is { } saved)
        {
            Project = saved;
            Session.Model.DefaultAssistant = saved.Configuration?.DefaultAssistant;
            Session.SetNames(Session.Names.WithProject(saved.Configuration));
            _liveCheck?.Again();
            Snackbar.Add("Configuration saved.", Severity.Success);
        }
    }

    private void Hint(string message) => Snackbar.Add(message, Severity.Warning);

    /// <summary>What the editor says when opening a workflow upgraded widgets (R4.17).</summary>
    /// <param name="count">How many widgets were upgraded.</param>
    /// <returns>The notice.</returns>
    public static string UpgradeNotice(int count) =>
        (count == 1 ? "1 widget was upgraded to its new version on opening." : $"{count} widgets were upgraded to their new versions on opening.")
        + " Their cards say what changed. Save keeps the upgrade; until then the stored workflow is unchanged.";

    private async Task SaveAsync()
    {
        if (!CanSave || Session is not { } session)
        {
            return;
        }

        session.Model.RecordVersions();
        var changes = session.Model.Changes;
        var document = session.Model.ToDocument();
        _saving = true;
        try
        {
            await RunAsync(async () =>
            {
                try
                {
                    var saved = await Editor.SaveWorkflowAsync(Id, new WorkflowSaveDto(_version, document), PageToken);
                    _version = saved.Version;
                    session.Model.MarkSaved(changes);
                    session.SetUpgrades([]);
                }
                catch (ApiException exception) when (exception.Status == 409)
                {
                    _conflict = true;
                }
            });
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task ReloadAsync()
    {
        _conflict = false;
        await RunAsync(LoadAsync);
    }

    private async Task ConfirmLeaveAsync(LocationChangingContext context)
    {
        if (_leaving || Session?.Model.IsDirty != true)
        {
            return;
        }

        var leave = await Dialogs.ShowMessageBoxAsync(
            "Leave without saving?",
            "This workflow has changes that aren't saved. If you leave now, they are lost.",
            yesText: "Leave",
            cancelText: "Stay");
        if (leave != true)
        {
            context.PreventNavigation();
        }
    }

    private void TogglePanel() => _panelOpen = !_panelOpen;

    private void ClosePanel() => _panelOpen = false;

    private async Task AddAsync(string typeId)
    {
        await _canvas!.AddAtCentreAsync(typeId);
        if (PanelMode == WidgetPanelMode.Floating)
        {
            _panelOpen = false;
        }
    }

    // Takes back the last one-click fix (R7.16).
    private void UndoFix() => Session?.Model.Undo();

    private Task ToggleLockAsync() => _canvas!.SetLockedAsync(!_canvas.Locked);

    private Task SetPanelModeAsync(WidgetPanelMode mode) => SavePreferenceAsync(new PreferencesChangeDto(WidgetPanel: mode));

    private Task SaveViewAsync(EditorView view) => SavePreferenceAsync(new PreferencesChangeDto(EditorView: view));

    private async Task SavePreferenceAsync(PreferencesChangeDto change)
    {
        try
        {
            await Preferences.SaveAsync(change, PageToken);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException)
        {
            // The choice applies on this page anyway; it just isn't remembered.
            Snackbar.Add("Your choice applies here, but it couldn't be remembered.", Severity.Info);
        }
    }

    private async Task RenameAsync()
    {
        var current = Project!;
        if (await ProjectDialog.ShowAsync(Dialogs, "Edit project", "Save", new ProjectInputDto(current.Name, current.Description, current.Category)) is not { } input)
        {
            return;
        }

        await RunAsync(async () => Project = await Api.UpdateProjectAsync(Id, input, PageToken));
    }

    // MudBlazor closes a menu only once its item's handler has finished, which for a dialog is when the dialog closes,
    // so items that open one close the menu first rather than leave it open behind the dialog.
    private Task CloseSettingsMenuAsync() => _settingsMenu!.CloseMenuAsync();

    private async Task FilesAsync()
    {
        await CloseSettingsMenuAsync();
        await ProjectFilesDialog.ShowAsync(Dialogs, Id, Project!.Name);
        if (Session is { } session)
        {
            // Files added or removed there are what the file fields offer.
            _ = LoadResourcesAsync(session);
        }
    }

    // History (R8.5): the workflow's versions, what changed between them, and Restore, which is a save of the old content.
    private async Task HistoryAsync()
    {
        await CloseSettingsMenuAsync();
        if (Session is not { } session
            || await WorkflowHistoryDialog.ShowAsync(Dialogs, Id, session.Model.ToDocument(), session.Model.Catalog, session.Model.IsDirty) is not { } number)
        {
            return;
        }

        if (session.Model.IsDirty && await Dialogs.ShowMessageBoxAsync(
                $"Restore version {number}?",
                "This workflow has changes that aren't saved. Restoring replaces them with the version's content; the versions already saved stay in the history.",
                yesText: "Restore",
                cancelText: "Cancel") != true)
        {
            return;
        }

        await RunAsync(async () =>
        {
            try
            {
                await Editor.RestoreWorkflowVersionAsync(Id, WorkflowDocument.MainId, number, _version, PageToken);
                await LoadAsync();
                Snackbar.Add($"Version {number} is restored, as a new version.", Severity.Success);
            }
            catch (ApiException exception) when (exception.Status == 409)
            {
                _conflict = true;
            }
        });
    }

    private async Task DeleteAsync()
    {
        await CloseSettingsMenuAsync();
        if (!await ProjectDialog.ConfirmDeleteAsync(Dialogs, Project!.Name))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.DeleteProjectAsync(Id, PageToken);

            // The deleted project's address leaves the history, so Back doesn't lead to a page that no longer exists.
            _leaving = true;
            Navigation.NavigateTo("projects", replace: true);
        });
    }

    private async Task OpenInspector()
    {
        _inspectorOpen = true;
        await LoadHistoryAsync();
    }

    private void CloseInspector() => _inspectorOpen = false;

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
            ?? "No Chat widget answered. Check that Chat's Question isn't linked.";
        session.Chat.Add(new ChatEntry(message, answer?.WidgetId, answer?.Answer, answer is null ? failure : null));
        _inspectorTab = StepInspector.ChatTab;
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
        _inspectorTab = chat is not null ? StepInspector.ChatTab : target is null ? 0 : StepInspector.StepTab;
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

            if (await Editor.GetActiveRunAsync(Id, WorkflowDocument.MainId, PageToken) is not { } active || session != Session || session.Run.IsRunning)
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
            session.SetPins(await Editor.GetPinsAsync(Id, WorkflowDocument.MainId, PageToken));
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
            var listing = await Editor.GetArtifactsAsync(Id, WorkflowDocument.MainId, null, null, PageToken);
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

    // The tools the workflow's widgets name.
    private static List<string> ToolNames(EditorSession session) =>
    [
        .. session.Model.Nodes
            .SelectMany(node => node.Descriptor?.NamedTools(node.Properties) ?? [])
            .Select(tool => tool.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    private async Task ImportAsync()
    {
        await CloseSettingsMenuAsync();
        if (await ImportDialog.ShowAsync(Dialogs) is { Project: { } project } imported)
        {
            Snackbar.Add($"Imported as \"{project.Name}\".", Severity.Success);

            // No version change is silent (R4.17): the file is stored upgraded, so its own opening has nothing to say.
            if (imported.Issues.Count(issue => issue.Code == IssueCodes.WidgetMigrated) is > 0 and var upgraded)
            {
                Snackbar.Add(upgraded == 1 ? "1 widget was upgraded to its new version." : $"{upgraded} widgets were upgraded to their new versions.", Severity.Info);
            }

            Navigation.NavigateTo($"projects/{project.Id}");
        }
    }

    /// <summary>
    /// Export (R4.13): the editor first asks the server whether the saved project can be exported. A refusal, such as a
    /// secret typed into a property (FCH3011), shows here with its advice, and the Issues tab opens on what Check says
    /// about the canvas; otherwise the browser downloads the file the server names.
    /// </summary>
    private async Task ExportAsync()
    {
        await CloseSettingsMenuAsync();
        try
        {
            await Editor.CheckExportAsync(Id, PageToken);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
            return;
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Message, Severity.Error, options => options.RequireInteraction = true);
            if (exception.Status == 422)
            {
                await CheckAsync();
            }

            return;
        }

        if (Session?.Model.IsDirty == true)
        {
            Snackbar.Add("The export has the last saved version. Save first to include your latest changes.", Severity.Info);
        }

        // A download: the browser saves the file the server names and stays on this page. The "unsaved changes" prompt
        // of the browser is lifted for the moment it takes, or it would ask whether to leave.
        _downloading = true;
        StateHasChanged();
        await Task.Delay(50, PageToken);
        Navigation.NavigateTo(ExportUrl, forceLoad: true);
        await Task.Delay(500, PageToken);
        _downloading = false;
    }

    private bool _downloading;

    private bool ConfirmExternalNavigation => Session?.Model.IsDirty == true && !_downloading;

    private async Task DuplicateAsync()
    {
        await CloseSettingsMenuAsync();
        await RunAsync(async () =>
        {
            var copy = await Editor.DuplicateProjectAsync(Id, PageToken);
            Snackbar.Add($"Duplicated as \"{copy.Name}\".", Severity.Success);
            Navigation.NavigateTo($"projects/{copy.Id}");
        });
    }
}
