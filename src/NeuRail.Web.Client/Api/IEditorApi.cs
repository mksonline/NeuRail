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

    /// <summary>Saves a workflow of a project, if nobody saved it since <see cref="WorkflowSaveDto.Version"/>.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="save">The version the editor has and the whole workflow.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new version.</returns>
    Task<WorkflowSavedDto> SaveWorkflowAsync(Guid projectId, WorkflowSaveDto save, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a workflow as the editor has it, unsaved changes included, and streams its events as they happen (R1.53).
    /// Cancelling the token closes the stream, which cancels the run on the server.
    /// </summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="request">The workflow, whether to reuse cached steps, and the one step to run again, if any.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The run's events: <see cref="RunStarted"/> first and <see cref="RunCompleted"/> last.</returns>
    IAsyncEnumerable<RunEvent> RunWorkflowAsync(Guid projectId, RunRequestDto request, CancellationToken cancellationToken);

    /// <summary>Steps, continues or stops a live run that stops at breakpoints (DEC-081); its stream reports what follows.</summary>
    /// <param name="runId">The run's id from <see cref="RunStarted"/>.</param>
    /// <param name="command">What to do.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns><see langword="true"/> when the run took it; <see langword="false"/> when it had moved on or ended.</returns>
    Task<bool> ControlRunAsync(string runId, RunCommand command, CancellationToken cancellationToken);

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
}
