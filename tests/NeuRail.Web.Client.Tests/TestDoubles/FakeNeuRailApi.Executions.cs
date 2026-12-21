using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>Executions, Check and the Marketplace: scripted answers and the requests sent.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The stored runs, newest first, with their events.</summary>
    public List<RunDetailDto> StoredRuns { get; } = [];

    /// <summary>The templates the Marketplace lists.</summary>
    public List<TemplateDto> Templates { get; } = [];

    /// <summary>The templates saved with Save as template, in order.</summary>
    public List<(Guid ProjectId, TemplateInputDto Input)> SavedTemplates { get; } = [];

    /// <summary>What Check answers.</summary>
    public CheckResultDto CheckResult { get; set; } = new([], new CostEstimateDto(0, 0, 0, 0, null), []);

    /// <summary>The Check requests sent, in order.</summary>
    public List<CheckRequestDto> Checks { get; } = [];

    /// <summary>Adds a stored run of a project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="status">How it ended.</param>
    /// <param name="startedAt">When it started.</param>
    /// <param name="events">Its events; a successful empty run by default.</param>
    /// <returns>The run.</returns>
    public RunDetailDto AddRun(ProjectDto project, RunStatus status = RunStatus.Succeeded, DateTime? startedAt = null, IReadOnlyList<RunEvent>? events = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var run = new RunDetailDto(
            new RunSummaryDto(NextId(), project.Id, project.Name, "main", status, null, startedAt ?? Now, 42, status == RunStatus.Failed ? "It failed." : null),
            new Dictionary<string, string>(),
            events ?? [new RunStarted("run", "main"), new RunCompleted(status, [], 42)]);
        StoredRuns.Add(run);
        return run;
    }

    /// <inheritdoc />
    public Task<RunPageDto> GetRunsAsync(Guid? projectId, string? workflowId, RunStatus? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetRuns {projectId}|{workflowId}|{status}|{page}", cancellationToken);
        var matches = StoredRuns.Select(run => run.Run)
            .Where(run => projectId is null || run.ProjectId == projectId)
            .Where(run => workflowId is null || run.WorkflowId == workflowId)
            .Where(run => status is null || run.Status == status)
            .OrderByDescending(run => run.StartedAt)
            .ToList();
        var last = Math.Max(1, (matches.Count + pageSize - 1) / pageSize);
        var served = Math.Clamp(page, 1, last);
        return Task.FromResult(new RunPageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    public Task<RunDetailDto> GetRunAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetRun {id}", cancellationToken);
        return Task.FromResult(StoredRuns.FirstOrDefault(run => run.Run.Id == id) ?? throw NotFound());
    }

    /// <inheritdoc />
    public Task DeleteRunAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteRun {id}", cancellationToken);
        return StoredRuns.RemoveAll(run => run.Run.Id == id) > 0 ? Task.CompletedTask : throw NotFound();
    }

    /// <inheritdoc />
    public Task<RunsDeletedDto> DeleteRunsBeforeAsync(DateTime before, Guid? projectId, CancellationToken cancellationToken)
    {
        Record($"DeleteRunsBefore {before:O}|{projectId}", cancellationToken);
        var deleted = StoredRuns.RemoveAll(run => run.Run.StartedAt < before && (projectId is null || run.Run.ProjectId == projectId));
        return Task.FromResult(new RunsDeletedDto(deleted));
    }

    /// <inheritdoc />
    public Task<CheckResultDto> CheckWorkflowAsync(Guid projectId, CheckRequestDto request, CancellationToken cancellationToken)
    {
        Record($"CheckWorkflow {projectId}", cancellationToken);
        Checks.Add(request);
        return Task.FromResult(CheckResult);
    }

    /// <inheritdoc />
    public Task CheckExportAsync(Guid projectId, CancellationToken cancellationToken)
    {
        Record($"CheckExport {projectId}", cancellationToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TemplateDto>> GetTemplatesAsync(string? search, string? category, CancellationToken cancellationToken)
    {
        Record($"GetTemplates {search}|{category}", cancellationToken);
        return Task.FromResult<IReadOnlyList<TemplateDto>>([.. Templates
            .Where(template => string.IsNullOrWhiteSpace(search) || template.Title.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(template => category is null || template.Category == category)]);
    }

    /// <inheritdoc />
    public Task<TemplateDto> SaveTemplateAsync(Guid projectId, TemplateInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"SaveTemplate {projectId}|{input.Title}|{input.Description}|{input.Category}", cancellationToken);
        SavedTemplates.Add((projectId, input));
        var template = new TemplateDto(NextId().ToString(), input.Title, input.Description, input.Category, false, [], Now);
        Templates.Add(template);
        return Task.FromResult(template);
    }

    /// <inheritdoc />
    public Task<ImportResultDto> UseTemplateAsync(string id, CancellationToken cancellationToken)
    {
        Record($"UseTemplate {id}", cancellationToken);
        var template = Templates.FirstOrDefault(item => item.Id == id) ?? throw NotFound();
        return Task.FromResult(new ImportResultDto(AddProject(template.Title, template.Description, template.Widgets, template.Category), [.. ImportIssues]));
    }

    /// <inheritdoc />
    public Task DeleteTemplateAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteTemplate {id}", cancellationToken);
        return Templates.RemoveAll(template => template.Id == id.ToString()) > 0 ? Task.CompletedTask : throw NotFound();
    }
}
