using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// The calls the workflow editor makes: the widget catalog, a project's workflows, runs, and moving projects in and out. Failures throw
/// <see cref="ApiException"/>; a stale save has status 409.
/// </summary>
public interface IEditorApi
{
    /// <summary>Gets the descriptors of every widget the server offers.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The descriptors, in catalog order.</returns>
    Task<IReadOnlyList<WidgetDescriptor>> GetWidgetsAsync(CancellationToken cancellationToken);

    /// <summary>Loads a workflow of a project.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="workflowId">The workflow id, such as <c>main</c>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The workflow with its version.</returns>
    Task<WorkflowDto> GetWorkflowAsync(Guid projectId, string workflowId, CancellationToken cancellationToken);

    /// <summary>Adds an empty workflow to a project (R10.7).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="input">The workflow's name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The new workflow's id and name.</returns>
    Task<ProjectWorkflowDto> CreateWorkflowAsync(Guid projectId, WorkflowCreateDto input, CancellationToken cancellationToken);

    /// <summary>Saves a workflow of a project, if nobody saved it since <see cref="WorkflowSaveDto.Version"/>.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="save">The version the editor has and the whole workflow.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new version.</returns>
    Task<WorkflowSavedDto> SaveWorkflowAsync(Guid projectId, WorkflowSaveDto save, CancellationToken cancellationToken);

    /// <summary>Lists a workflow's versions, newest first (R8.5).</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="workflowId">The workflow id, such as <c>main</c>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The history.</returns>
    Task<WorkflowHistoryDto> GetWorkflowHistoryAsync(Guid projectId, string workflowId, CancellationToken cancellationToken);

    /// <summary>Loads one version of a workflow (R8.5), to compare it or look at it.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="number">The version's number.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The version with its workflow.</returns>
    Task<WorkflowVersionDetailDto> GetWorkflowVersionAsync(Guid projectId, string workflowId, int number, CancellationToken cancellationToken);

    /// <summary>
    /// Restores a version (R8.5): saves its content as the workflow's next version, if nobody saved the workflow since
    /// <paramref name="version"/>; otherwise the call fails with status 409, as a stale save does.
    /// </summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="number">The number of the version to restore.</param>
    /// <param name="version">The stored version the editor loaded or last saved.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new stored version.</returns>
    Task<WorkflowSavedDto> RestoreWorkflowVersionAsync(Guid projectId, string workflowId, int number, int version, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a workflow as the editor has it, unsaved changes included, and streams its events as they happen (R1.53).
    /// Cancelling the token only closes the stream: the run goes on on the server (R8.10). Stop it with
    /// <see cref="ControlRunAsync"/> and <see cref="RunCommand.Stop"/>.
    /// </summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="request">The workflow, whether to reuse cached steps, and the one step to run again, if any.</param>
    /// <param name="cancellationToken">Stops following the run.</param>
    /// <param name="accepted">
    /// Called once, before the first event, with the run's id and what it waits for when it is over a cap (R8.17): the
    /// run can then be stopped before it starts.
    /// </param>
    /// <returns>The run's events: <see cref="RunStarted"/> first and <see cref="RunCompleted"/> last.</returns>
    IAsyncEnumerable<RunEvent> RunWorkflowAsync(Guid projectId, RunRequestDto request, CancellationToken cancellationToken, Action<RunWaits.Accepted>? accepted = null);

    /// <summary>
    /// A run's events after a position (R8.13, R8.14): what the caller missed, then each event as it happens, to the
    /// run's end. A run that is over replays from its record. Positions count the run's events from 1.
    /// </summary>
    /// <param name="runId">The run's id from <see cref="RunStarted"/>.</param>
    /// <param name="after">The position of the last event the caller has; 0 for all of them.</param>
    /// <param name="cancellationToken">Stops following the run.</param>
    /// <returns>The events after that position. It fails with 404 when the caller has no such run.</returns>
    IAsyncEnumerable<RunEvent> FollowRunAsync(string runId, int after, CancellationToken cancellationToken);

    /// <summary>The caller's own run of a workflow that still waits or runs, so a reloaded editor follows it again (R8.13).</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The run, or <see langword="null"/> when none of the caller's runs of the workflow is live.</returns>
    Task<ActiveRunDto?> GetActiveRunAsync(Guid projectId, string workflowId, CancellationToken cancellationToken);

    /// <summary>
    /// Steps or continues a live run that is paused (DEC-081), pauses one that runs (R8.16), or stops any live run of the caller's (R8.11); the run's
    /// stream reports what follows.
    /// </summary>
    /// <param name="runId">The run's id from <see cref="RunStarted"/>.</param>
    /// <param name="command">What to do.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns><see langword="true"/> when the run took it; <see langword="false"/> when it had moved on or ended.</returns>
    Task<bool> ControlRunAsync(string runId, RunCommand command, CancellationToken cancellationToken);

    /// <summary>Answers a widget of a live run that asks before it acts (R7.7); the run's stream reports what follows.</summary>
    /// <param name="runId">The run's id from <see cref="RunStarted"/>.</param>
    /// <param name="approvalId">The question's id from <see cref="ApprovalRequested"/>.</param>
    /// <param name="allow">Whether the widget may do it, once.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns><see langword="true"/> when the run took the answer; <see langword="false"/> when it no longer waits for it.</returns>
    Task<bool> AnswerApprovalAsync(string runId, string approvalId, bool allow, CancellationToken cancellationToken);

    /// <summary>Lists the sample data pinned on a workflow's output ports (R3.24, DEC-091).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The pins.</returns>
    Task<IReadOnlyList<PinDto>> GetPinsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken);

    /// <summary>Pins sample data on a widget's output port (DEC-091), replacing any pin there; the server stores it masked.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="widgetId">The widget.</param>
    /// <param name="portId">The output port.</param>
    /// <param name="input">The data type and the text or CSV.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The pin as kept.</returns>
    Task<PinDto> PinAsync(Guid projectId, string workflowId, string widgetId, string portId, PinInputDto input, CancellationToken cancellationToken);

    /// <summary>Removes the pin on a widget's output port (DEC-091).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="widgetId">The widget.</param>
    /// <param name="portId">The output port.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it's removed (or was already gone).</returns>
    Task UnpinAsync(Guid projectId, string workflowId, string widgetId, string portId, CancellationToken cancellationToken);

    /// <summary>
    /// <i>Continue with my edits</i> (DEC-091): continues a run paused before a widget with that widget's new properties.
    /// </summary>
    /// <param name="runId">The run's id from <see cref="RunStarted"/>.</param>
    /// <param name="properties">The paused widget's whole new properties.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>
    /// <see langword="null"/> when the run took them; otherwise why not: the properties' errors (the run stays paused), or
    /// none when the run had moved on or ended.
    /// </returns>
    Task<IReadOnlyList<string>?> ContinueWithEditsAsync(string runId, System.Text.Json.Nodes.JsonObject properties, CancellationToken cancellationToken);

    /// <summary>Imports a project file as a new project, or reports why it can't (R1.32).</summary>
    /// <param name="import">The file's text, and whether to import despite warnings.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The report, with the new project when the import went ahead.</returns>
    Task<ImportResultDto> ImportProjectAsync(ImportDto import, CancellationToken cancellationToken);

    /// <summary>Copies a project with its workflows and files into a new project named "&lt;name&gt; (copy)" (R1.35).</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new project.</returns>
    Task<ProjectDto> DuplicateProjectAsync(Guid projectId, CancellationToken cancellationToken);

    /// <summary>Checks the workflow on the canvas without running it (R1.24, R1.58).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="request">The workflow, unsaved changes included.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The issues a run would raise, the cost estimate and the widgets to upgrade.</returns>
    Task<CheckResultDto> CheckWorkflowAsync(Guid projectId, CheckRequestDto request, CancellationToken cancellationToken);

    /// <summary>
    /// Asks whether the saved project can be exported, without downloading it (R4.13): a refused export, such as one with
    /// a secret typed into a property (FCH3011), throws an <see cref="ApiException"/> with status 422 and what to do, so
    /// the editor can show it before the browser fetches the file.
    /// </summary>
    /// <param name="projectId">The project.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the export is allowed.</returns>
    Task CheckExportAsync(Guid projectId, CancellationToken cancellationToken);
    /// <summary>Lists a project's kept artifacts (DEC-093), newest first, with the runs that used them and the count per widget.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="widgetId">Only this widget's, or <see langword="null"/>.</param>
    /// <param name="runId">Only those this run used, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The artifacts.</returns>
    Task<ArtifactListDto> GetArtifactsAsync(Guid projectId, string workflowId, string? widgetId, string? runId, CancellationToken cancellationToken);

    /// <summary>One artifact with its versions and uses (DEC-093).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The detail, or <see langword="null"/> when it is gone.</returns>
    Task<ArtifactDetailDto?> GetArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken);

    /// <summary>An artifact's preview (DEC-093): text or an image, or why there is none.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The preview.</returns>
    Task<ArtifactContentDto> GetArtifactContentAsync(Guid projectId, string artifactId, CancellationToken cancellationToken);

    /// <summary>Pins or unpins an artifact (DEC-093).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="pinned">Pin or unpin.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is done.</returns>
    Task PinArtifactAsync(Guid projectId, string artifactId, bool pinned, CancellationToken cancellationToken);

    /// <summary>Moves an artifact to the trash (DEC-093); a step that needs it makes it again.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is done.</returns>
    Task DeleteArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken);

    /// <summary>Each widget's latest inferences in a workflow (DEC-093), for the Decisions tab.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The inferences by widget.</returns>
    Task<DecisionsDto> GetDecisionsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken);
}
