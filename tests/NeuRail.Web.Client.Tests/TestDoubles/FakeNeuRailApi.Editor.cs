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
        var (version, document) = WorkflowOf(projectId);
        return Task.FromResult(new WorkflowDto(version, Now, document) { Upgrades = WorkflowUpgrades.GetValueOrDefault(projectId) ?? [] });
    }

    /// <inheritdoc />
    public async Task<WorkflowSavedDto> SaveWorkflowAsync(Guid projectId, WorkflowSaveDto save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);
        Record($"SaveWorkflow {projectId}|{save.Version}", cancellationToken);
        SavedWorkflows.Add(save);
        await SaveWorkflowHold.WaitAsync(cancellationToken);
        var (version, _) = WorkflowOf(projectId);
        if (version != save.Version)
        {
            throw new ApiException("This workflow was saved from another tab or device after you opened it.", 409);
        }

        Workflows[projectId] = (version + 1, save.Document);
        return new WorkflowSavedDto(version + 1, Now);
    }

    private (int Version, WorkflowDocument Document) WorkflowOf(Guid projectId) =>
        Workflows.TryGetValue(projectId, out var stored) ? stored : (1, new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" });
}
