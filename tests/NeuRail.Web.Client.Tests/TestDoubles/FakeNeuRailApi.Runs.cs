using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>Runs, export, import and duplicate: scripted answers and the requests sent.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The events each run streams; a successful empty run by default.</summary>
    public List<RunEvent> RunEvents { get; } = [new RunStarted("run-1", "main"), new RunCompleted(RunStatus.Succeeded, [], 5)];

    /// <summary>Holds the run after its events until it completes or is cancelled, to test a running run.</summary>
    public Task RunHold { get; set; } = Task.CompletedTask;

    /// <summary>The run requests sent, in order.</summary>
    public List<RunRequestDto> RunRequests { get; } = [];

    /// <summary>The run commands sent (DEC-081), in order, with the run id.</summary>
    public List<(string RunId, RunCommand Command)> RunCommands { get; } = [];

    /// <summary>The import requests sent, in order.</summary>
    public List<ImportDto> Imports { get; } = [];

    /// <summary>The issues an import reports; when none are errors and the request says anyway (or there are none), it imports.</summary>
    public List<ValidationIssue> ImportIssues { get; } = [];

    /// <inheritdoc />
    public async IAsyncEnumerable<RunEvent> RunWorkflowAsync(Guid projectId, RunRequestDto request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Record($"RunWorkflow {projectId}|{request?.TargetWidgetId}|{request?.UseCache}", cancellationToken);
        RunRequests.Add(request!);
        foreach (var runEvent in RunEvents)
        {
            yield return runEvent;
        }

        await RunHold.WaitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> ControlRunAsync(string runId, RunCommand command, CancellationToken cancellationToken)
    {
        Record($"ControlRun {runId}|{command}", cancellationToken);
        RunCommands.Add((runId, command));
        return Task.FromResult(true);
    }

    /// <inheritdoc />
    public Task<ImportResultDto> ImportProjectAsync(ImportDto import, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        Record($"ImportProject {import.ImportAnyway}", cancellationToken);
        Imports.Add(import);
        var blocked = ImportIssues.Exists(issue => issue.Severity == IssueSeverity.Error)
            || (!import.ImportAnyway && ImportIssues.Exists(issue => issue.Severity == IssueSeverity.Warning));
        return Task.FromResult(new ImportResultDto(blocked ? null : AddProject("Imported"), [.. ImportIssues]));
    }

    /// <inheritdoc />
    public Task<ProjectDto> DuplicateProjectAsync(Guid projectId, CancellationToken cancellationToken)
    {
        Record($"DuplicateProject {projectId}", cancellationToken);
        var source = Projects.FirstOrDefault(project => project.Id == projectId) ?? throw NotFound();
        return Task.FromResult(AddProject(source.Name + " (copy)", source.Description, source.Widgets, source.Category));
    }
}
