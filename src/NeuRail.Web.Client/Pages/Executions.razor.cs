using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// Executions (R1.41): every stored run of the workspace, newest first, with its project, workflow, status, start time
/// and duration; filters by project and status; opening a run shows it in the project's Step Inspector, and two runs of
/// the same workflow open side by side to compare (R1.58); one run, or every run before a date, can be deleted.
/// Runs that still wait or run are listed too (R8.18): what a waiting one waits for, whether a running one waits for
/// its starter, and a Stop for the caller's own.
/// </summary>
public sealed partial class Executions
{
    /// <summary>Runs per page.</summary>
    public const int PageSize = 20;

    private const int ProjectPageSize = 100;

    private readonly HashSet<Guid> _picked = [];
    private IReadOnlyList<ProjectDto> _projects = [];
    private Guid? _project;
    private RunStatus? _status;
    private DateTime? _before;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    private RunPageDto? Data { get; set; }

    private int CurrentPage { get; set; } = 1;

    private int PageCount => Data is null ? 0 : (Data.Total + Data.PageSize - 1) / Data.PageSize;

    private string EmptyText => _project is null && _status is null
        ? "No runs yet. Run a workflow on its project page: every run is listed here."
        : "No runs match the filters.";

    /// <summary>
    /// The address that compares the two picked runs: both of the same project and workflow, the newer one shown and the
    /// older one compared with it; <see langword="null"/> unless exactly two such runs are picked.
    /// </summary>
    private string? CompareHref
    {
        get
        {
            var picked = Data?.Items.Where(run => _picked.Contains(run.Id)).OrderByDescending(run => run.StartedAt).ToList() ?? [];
            return picked.Count == 2 && picked[0].ProjectId == picked[1].ProjectId && picked[0].WorkflowId == picked[1].WorkflowId
                ? $"projects/{picked[0].ProjectId}?run={picked[0].Id}&compare={picked[1].Id}"
                : null;
        }
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        try
        {
            _projects = (await Api.GetProjectsAsync(null, 1, ProjectPageSize, PageToken)).Items;
        }
        catch (ApiException exception) when (exception.Status != ApiException.Unauthorized)
        {
            _projects = []; // the project filter is a help; the list works without it
        }

        await ReloadAsync();
    }

    private static string OpenHref(RunSummaryDto run) => $"projects/{run.ProjectId}?run={run.Id}";

    private static string WorkflowText(RunSummaryDto run) => run.TargetWidgetId is null ? run.WorkflowId : $"{run.WorkflowId} (one step)";

    /// <summary>The version a run used, as the list shows it (R8.7).</summary>
    /// <param name="run">The run.</param>
    /// <returns><c>version 3</c>, <c>unsaved changes</c>, or <see langword="null"/> for a run from before versions.</returns>
    public static string? VersionText(RunSummaryDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.WorkflowVersion is { } number
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"version {number}")
            : run.UnsavedChanges ? "unsaved changes" : null;
    }

    private static string VersionTitle(RunSummaryDto run) => run.UnsavedChanges
        ? "This run ran changes that weren't saved. The workflow as it ran is kept while the run is."
        : "The version of the workflow that ran; the project's History lists it.";

    /// <summary>How a run's status reads: how it ended, or that it waits, runs or was cut short by the server (R8.15).</summary>
    /// <param name="run">The run.</param>
    /// <returns>The text of its status chip.</returns>
    public static string StatusText(RunSummaryDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Stage switch
        {
            RunStage.Queued => "Waiting",
            RunStage.Running when run.Paused => "Paused",
            RunStage.Running => "Running",
            RunStage.Interrupted => "Interrupted",
            _ => run.Status.ToString(),
        };
    }

    private static Color ColorOf(RunSummaryDto run) => run.Stage switch
    {
        RunStage.Queued or RunStage.Running => Color.Info,
        RunStage.Interrupted => Color.Warning,
        _ => run.Status switch
        {
            RunStatus.Succeeded => Color.Success,
            RunStatus.Failed => Color.Error,
            _ => Color.Warning,
        },
    };

    private async Task ReloadAsync()
    {
        Data = await Api.GetRunsAsync(_project, null, _status, CurrentPage, PageSize, PageToken);
        CurrentPage = Data.Page;
        _picked.IntersectWith(Data.Items.Select(run => run.Id));
    }

    private Task RefreshAsync() => RunAsync(ReloadAsync);

    private Task FilterProjectAsync(Guid? project)
    {
        _project = project;
        CurrentPage = 1;
        return RunAsync(ReloadAsync);
    }

    private Task FilterStatusAsync(RunStatus? status)
    {
        _status = status;
        CurrentPage = 1;
        return RunAsync(ReloadAsync);
    }

    private Task GoToPageAsync(int page)
    {
        CurrentPage = page;
        return RunAsync(ReloadAsync);
    }

    private void Pick(Guid id, bool picked)
    {
        if (picked)
        {
            _picked.Add(id);
        }
        else
        {
            _picked.Remove(id);
        }
    }

    private void SetBefore(DateTime? date) => _before = date;

    /// <summary>What the list says under a run's status: its first error, or what a waiting run waits for (R8.18).</summary>
    /// <param name="run">The run.</param>
    /// <returns>The line, or <see langword="null"/> for none.</returns>
    public static string? NoteText(RunSummaryDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Stage switch
        {
            RunStage.Queued when run.Waits is { } waits => RunWaits.Text(waits),
            RunStage.Running when run.Paused => "It waits for the person who started it.",
            _ => run.Message,
        };
    }

    // Stop is for the caller's own run that still waits or runs (R8.11); the list then shows how it ended.
    private Task StopAsync(RunSummaryDto run) => RunAsync(async () =>
    {
        if (!await Editor.ControlRunAsync(run.Id.ToString("N"), RunCommand.Stop, PageToken))
        {
            Snackbar.Add("The run had already ended.", Severity.Info);
        }

        await ReloadAsync();
    });

    private async Task DeleteAsync(RunSummaryDto run)
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete run",
            Message = $"Delete the run of \"{run.ProjectName}\" from {RunMonitor.When(run.StartedAt)}? This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer == true)
        {
            await RunAsync(async () =>
            {
                await Api.DeleteRunAsync(run.Id, PageToken);
                await ReloadAsync();
            });
        }
    }

    // Runs before the start of the chosen day, in the browser's time zone.
    private async Task DeleteOlderAsync()
    {
        if (_before is not { } day)
        {
            return;
        }

        var scope = _project is { } project && _projects.FirstOrDefault(item => item.Id == project) is { } chosen ? $" of \"{chosen.Name}\"" : string.Empty;
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete older runs",
            Message = $"Delete every run{scope} that started before {day:d MMM yyyy}? This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer != true)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var deleted = await Api.DeleteRunsBeforeAsync(DateTime.SpecifyKind(day.Date, DateTimeKind.Local).ToUniversalTime(), _project, PageToken);
            Snackbar.Add(deleted.Deleted == 1 ? "Deleted 1 run." : $"Deleted {deleted.Deleted} runs.", Severity.Success);
            CurrentPage = 1;
            await ReloadAsync();
        });
    }

    /// <summary>More on who started a run (R4.11), for the cell's tooltip: whether they were an administrator, and what triggered it.</summary>
    /// <param name="run">The run.</param>
    /// <returns>Such as <c>An administrator, from the editor.</c>, or <see langword="null"/> when nothing is known.</returns>
    public static string? StartedByTitle(RunSummaryDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var who = run.StartedByAdministrator switch
        {
            true => "An administrator",
            false => "A user",
            _ => null,
        };
        var how = run.Trigger is { Length: > 0 } trigger ? $"from the {trigger}" : null;
        return (who, how) switch
        {
            (null, null) => null,
            (null, _) => $"Started {how}.",
            (_, null) => who + ".",
            _ => $"{who}, {how}.",
        };
    }
}
