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

    /// <summary>After how many events a started run's stream breaks, as a lost connection does; never by default.</summary>
    public int? RunBreaksAfter { get; set; }

    /// <summary>The caller's run that still waits or runs, which a reloaded editor finds (R8.13); none by default.</summary>
    public ActiveRunDto? ActiveRun { get; set; }

    /// <summary>How many times the active run was asked for.</summary>
    public int ActiveRunAsked { get; private set; }

    /// <summary>The run logs by run id: what following a run gives from a position. A run that isn't here answers 404.</summary>
    public Dictionary<string, List<RunEvent>> RunLogs { get; } = [];

    /// <summary>The runs followed, in order, with the position each was followed from.</summary>
    public List<(string RunId, int After)> Followed { get; } = [];

    /// <summary>The run requests sent, in order.</summary>
    public List<RunRequestDto> RunRequests { get; } = [];

    /// <summary>The run commands sent (DEC-081), in order, with the run id.</summary>
    public List<(string RunId, RunCommand Command)> RunCommands { get; } = [];

    /// <summary>The properties sent with Continue with my edits (DEC-091), in order, with the run id.</summary>
    public List<(string RunId, System.Text.Json.Nodes.JsonObject Properties)> ContinuedEdits { get; } = [];

    /// <summary>What Continue with my edits answers: <see langword="null"/> (taken), errors, or none (the run moved on).</summary>
    public IReadOnlyList<string>? ContinueEditsAnswer { get; set; }

    /// <summary>What a run's stream says before its first event: its id and what it waits for (R8.17); none by default, as before M31.</summary>
    public RunWaits.Accepted? RunAccepted { get; set; }

    /// <summary>The run commands the server doesn't take: the run moved on, or there is no place for it (409). None by default.</summary>
    public HashSet<RunCommand> RefusedCommands { get; } = [];

    /// <summary>The import requests sent, in order.</summary>
    public List<ImportDto> Imports { get; } = [];

    /// <summary>The issues an import reports; when none are errors and the request says anyway (or there are none), it imports.</summary>
    public List<ValidationIssue> ImportIssues { get; } = [];

    /// <inheritdoc />
    public async IAsyncEnumerable<RunEvent> RunWorkflowAsync(
        Guid projectId, RunRequestDto request, [EnumeratorCancellation] CancellationToken cancellationToken, Action<RunWaits.Accepted>? accepted = null)
    {
        Record($"RunWorkflow {projectId}|{request?.TargetWidgetId}|{request?.UseCache}", cancellationToken);
        RunRequests.Add(request!);
        if (RunAccepted is { } start)
        {
            accepted?.Invoke(start);
        }

        foreach (var runEvent in RunBreaksAfter is { } count ? RunEvents.Take(count) : RunEvents)
        {
            yield return runEvent;
        }

        if (RunBreaksAfter is not null)
        {
            yield break;
        }

        // A held run ends when it is stopped, as on the server (R8.11): its stream reports the end.
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = _stopped.Task;
        if (await Task.WhenAny(RunHold, stopped).WaitAsync(cancellationToken) == stopped)
        {
            yield return new RunCompleted(RunStatus.Cancelled, [], 0);
            yield break;
        }

        await RunHold;
    }

    private TaskCompletionSource? _stopped;

    /// <inheritdoc />
    public async IAsyncEnumerable<RunEvent> FollowRunAsync(string runId, int after, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Record($"FollowRun {runId}|{after}", cancellationToken);
        Followed.Add((runId, after));
        if (!RunLogs.TryGetValue(runId, out var log))
        {
            throw new ApiException("The server answered 404.", 404);
        }

        foreach (var runEvent in log.Skip(after))
        {
            yield return runEvent;
        }

        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ActiveRunDto?> GetActiveRunAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        // Asked once on every page load: counted, and kept out of the call list the pages' tests read.
        ActiveRunAsked++;
        return Task.FromResult(ActiveRun);
    }

    /// <inheritdoc />
    public Task<bool> ControlRunAsync(string runId, RunCommand command, CancellationToken cancellationToken)
    {
        Record($"ControlRun {runId}|{command}", cancellationToken);
        RunCommands.Add((runId, command));
        if (command == RunCommand.Stop)
        {
            _stopped?.TrySetResult();
        }

        return Task.FromResult(!RefusedCommands.Contains(command));
    }

    /// <summary>The answers to widgets that asked before they act, in order (R7.7).</summary>
    public List<(string RunId, string ApprovalId, bool Allow)> ApprovalAnswers { get; } = [];

    /// <summary>Whether the run still waits for the answers the page sends.</summary>
    public bool TakesApprovalAnswers { get; set; } = true;

    /// <inheritdoc />
    public Task<bool> AnswerApprovalAsync(string runId, string approvalId, bool allow, CancellationToken cancellationToken)
    {
        Record($"AnswerApproval {runId}|{approvalId}|{allow}", cancellationToken);
        ApprovalAnswers.Add((runId, approvalId, allow));
        return Task.FromResult(TakesApprovalAnswers);
    }

    /// <summary>The pins the fake keeps, by project and workflow (DEC-091).</summary>
    public List<(Guid ProjectId, string WorkflowId, PinDto Pin)> Pins { get; } = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<PinDto>> GetPinsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        Record($"GetPins {projectId}|{workflowId}", cancellationToken);
        return Task.FromResult<IReadOnlyList<PinDto>>([.. Pins.Where(pin => pin.ProjectId == projectId && pin.WorkflowId == workflowId).Select(pin => pin.Pin)]);
    }

    /// <inheritdoc />
    public Task<PinDto> PinAsync(Guid projectId, string workflowId, string widgetId, string portId, PinInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"Pin {widgetId}.{portId}|{input.DataType}", cancellationToken);
        Pins.RemoveAll(pin => pin.ProjectId == projectId && pin.WorkflowId == workflowId && pin.Pin.WidgetId == widgetId && pin.Pin.PortId == portId);
        var pin = new PinDto(widgetId, portId, input.DataType, input.Value);
        Pins.Add((projectId, workflowId, pin));
        return Task.FromResult(pin);
    }

    /// <inheritdoc />
    public Task UnpinAsync(Guid projectId, string workflowId, string widgetId, string portId, CancellationToken cancellationToken)
    {
        Record($"Unpin {widgetId}.{portId}", cancellationToken);
        Pins.RemoveAll(pin => pin.ProjectId == projectId && pin.WorkflowId == workflowId && pin.Pin.WidgetId == widgetId && pin.Pin.PortId == portId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>?> ContinueWithEditsAsync(string runId, System.Text.Json.Nodes.JsonObject properties, CancellationToken cancellationToken)
    {
        Record($"ContinueWithEdits {runId}", cancellationToken);
        ContinuedEdits.Add((runId, properties));
        return Task.FromResult(ContinueEditsAnswer);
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
