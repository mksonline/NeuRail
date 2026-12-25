namespace NeuRail.Web.Client.Api;

/// <summary>The caller's own run of a workflow that still waits or runs (R8.13), so a reloaded editor can follow it again.</summary>
/// <param name="RunId">The run's id, as <see cref="NeuRail.Core.Runs.RunStarted"/> gives it.</param>
/// <param name="StartedAt">When the run was asked for (UTC).</param>
/// <param name="TargetWidgetId">The one step the run was asked to run, if any.</param>
public sealed record ActiveRunDto(string RunId, DateTime StartedAt, string? TargetWidgetId)
{
    /// <summary>What the run waits for before it starts (R8.17), one of <see cref="RunWaits"/>; <see langword="null"/> once it has started.</summary>
    public string? Waits { get; init; }
}
