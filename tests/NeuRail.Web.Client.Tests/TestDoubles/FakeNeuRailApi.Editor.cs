using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>The editor's calls: the widget catalog and each project's <c>main</c> workflow, version-checked on save.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The widgets the server offers; the five built-in ones and the test ones by default.</summary>
    public List<WidgetDescriptor> Widgets { get; } = [.. TestWidgets.All];

    /// <summary>The stored workflows by project: version and document; a project without one has an empty one.</summary>
    public Dictionary<Guid, (int Version, WorkflowDocument Document)> Workflows { get; } = [];

    /// <summary>A project's workflows other than <c>main</c> (R10.7), by project and workflow id: version and document.</summary>
    public Dictionary<(Guid Project, string Workflow), (int Version, WorkflowDocument Document)> OtherWorkflows { get; } = [];

    /// <summary>The agents opening a project's workflow made of older widgets' settings (DEC-172), by project; none unless set.</summary>
    public Dictionary<Guid, IReadOnlyList<AgentDefinition>> WorkflowAgents { get; } = [];

    /// <summary>The saves sent, in order.</summary>
    public List<WorkflowSaveDto> SavedWorkflows { get; } = [];

    /// <summary>What opening a project's workflow upgraded (R4.17), by project; none unless set.</summary>
    public Dictionary<Guid, IReadOnlyList<NeuRail.Core.Validation.ValidationIssue>> WorkflowUpgrades { get; } = [];

    /// <summary>Holds each save until it completes, to test the Saving state.</summary>
    public Task SaveWorkflowHold { get; set; } = Task.CompletedTask;

    /// <inheritdoc />
    public Task<IReadOnlyList<WidgetDescriptor>> GetWidgetsAsync(CancellationToken cancellationToken)
    {
        Record("GetWidgets", cancellationToken);
        return Task.FromResult<IReadOnlyList<WidgetDescriptor>>([.. Widgets]);
    }

    /// <inheritdoc />
    public Task<WorkflowDto> GetWorkflowAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        Record($"GetWorkflow {projectId}|{workflowId}", cancellationToken);
        var (version, document) = WorkflowOf(projectId, workflowId);
        return Task.FromResult(new WorkflowDto(version, Now, document)
        {
            Upgrades = WorkflowUpgrades.GetValueOrDefault(projectId) ?? [],
            Agents = WorkflowAgents.GetValueOrDefault(projectId) ?? [],
        });
    }

    /// <inheritdoc />
    public Task<ProjectWorkflowDto> CreateWorkflowAsync(Guid projectId, WorkflowCreateDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateWorkflow {projectId}|{input.Name}", cancellationToken);
        var index = Projects.FindIndex(project => project.Id == projectId);
        if (index < 0)
        {
            throw NotFound();
        }

        var made = new ProjectWorkflowDto($"flow-{OtherWorkflows.Count + 2}", input.Name);
        OtherWorkflows[(projectId, made.Id)] = (1, new WorkflowDocument { Id = made.Id, Name = made.Name });
        Projects[index] = Projects[index] with { Workflows = [.. Projects[index].Workflows, made] };
        return Task.FromResult(made);
    }

    /// <inheritdoc />
    public async Task<WorkflowSavedDto> SaveWorkflowAsync(Guid projectId, WorkflowSaveDto save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);
        Record($"SaveWorkflow {projectId}|{save.Version}", cancellationToken);
        SavedWorkflows.Add(save);
        await SaveWorkflowHold.WaitAsync(cancellationToken);
        var (version, _) = WorkflowOf(projectId, save.Document.Id);
        if (version != save.Version)
        {
            throw new ApiException("This workflow was saved from another tab or device after you opened it.", 409);
        }

        if (save.Document.Id == WorkflowDocument.MainId)
        {
            Workflows[projectId] = (version + 1, save.Document);
        }
        else
        {
            OtherWorkflows[(projectId, save.Document.Id)] = (version + 1, save.Document);
        }

        // As the server does: the save stores the agents the upgrade made (DEC-172).
        if (WorkflowAgents.Remove(projectId, out var pending) && Projects.FindIndex(project => project.Id == projectId) is >= 0 and var at)
        {
            var configuration = Projects[at].Configuration ?? new ProjectConfiguration();
            Projects[at] = Projects[at] with { Configuration = configuration with { Agents = [.. configuration.Agents ?? [], .. pending] } };
        }

        return new WorkflowSavedDto(version + 1, Now);
    }

    /// <summary>The versions of each project's workflow (R8.5), oldest first; none unless a test adds them.</summary>
    public Dictionary<Guid, List<WorkflowVersionDetailDto>> WorkflowVersions { get; } = [];

    /// <inheritdoc />
    public Task<WorkflowHistoryDto> GetWorkflowHistoryAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        Record($"GetWorkflowHistory {projectId}|{workflowId}", cancellationToken);
        var versions = WorkflowVersions.GetValueOrDefault(projectId) ?? [];
        return Task.FromResult(new WorkflowHistoryDto([.. versions.Select(version => version.Version).Reverse()], versions.Count));
    }

    /// <inheritdoc />
    public Task<WorkflowVersionDetailDto> GetWorkflowVersionAsync(Guid projectId, string workflowId, int number, CancellationToken cancellationToken)
    {
        Record($"GetWorkflowVersion {projectId}|{number}", cancellationToken);
        return Task.FromResult((WorkflowVersions.GetValueOrDefault(projectId) ?? []).FirstOrDefault(version => version.Version.Number == number)
            ?? throw new ApiException("Not found.", 404));
    }

    /// <inheritdoc />
    public Task<WorkflowSavedDto> RestoreWorkflowVersionAsync(Guid projectId, string workflowId, int number, int version, CancellationToken cancellationToken)
    {
        Record($"RestoreWorkflowVersion {projectId}|{number}|{version}", cancellationToken);
        var versions = WorkflowVersions.GetValueOrDefault(projectId) ?? [];
        var restored = versions.FirstOrDefault(item => item.Version.Number == number) ?? throw new ApiException("Not found.", 404);
        var (stored, _) = WorkflowOf(projectId);
        if (stored != version)
        {
            throw new ApiException("This workflow was saved from another tab or device after you opened it.", 409);
        }

        Workflows[projectId] = (stored + 1, restored.Document);
        versions.Add(new WorkflowVersionDetailDto(new WorkflowVersionDto(versions.Count + 1, Now, null) { RestoredFrom = number, Current = true }, restored.Document));
        return Task.FromResult(new WorkflowSavedDto(stored + 1, Now));
    }

    private (int Version, WorkflowDocument Document) WorkflowOf(Guid projectId, string workflowId) =>
        workflowId == WorkflowDocument.MainId ? WorkflowOf(projectId)
        : OtherWorkflows.TryGetValue((projectId, workflowId), out var other) ? other
        : throw new ApiException("Not found.", 404);

    private (int Version, WorkflowDocument Document) WorkflowOf(Guid projectId) =>
        Workflows.TryGetValue(projectId, out var stored) ? stored : (1, new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" });
}
