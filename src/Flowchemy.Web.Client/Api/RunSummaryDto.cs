using Flowchemy.Core.Runs;

namespace Flowchemy.Web.Client.Api;

/// <summary>A stored run in Executions (R1.41).</summary>
/// <param name="Id">The run id.</param>
/// <param name="ProjectId">The project it belongs to.</param>
/// <param name="ProjectName">The project's name now.</param>
/// <param name="WorkflowId">The workflow that ran, such as <c>main</c>.</param>
/// <param name="Status">How it ended.</param>
/// <param name="TargetWidgetId">The widget "Run this step" aimed at, or <see langword="null"/> for a whole run.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="ElapsedMilliseconds">How long it took.</param>
/// <param name="Message">Its first error, shortened, or <see langword="null"/>.</param>
public sealed record RunSummaryDto(
    Guid Id,
    Guid ProjectId,
    string ProjectName,
    string WorkflowId,
    RunStatus Status,
    string? TargetWidgetId,
    DateTime StartedAt,
    long ElapsedMilliseconds,
    string? Message);
