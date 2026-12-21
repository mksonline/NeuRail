using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Starts the programs the media widgets declare (FFmpeg, Flite; M13.2 V1): the path comes from the environment
/// detector, the arguments are NeuRail's own, user text goes only into work-folder files, and the network is cut where
/// this server can (the programs work offline, so isolation is used when available and not required).
/// </summary>
/// <param name="environment">Finds the programs.</param>
/// <param name="options">The tool settings: the work folder.</param>
/// <param name="logger">Logs program failures, never their inputs.</param>
public sealed partial class MediaPrograms(EnvironmentDetector environment, IOptions<ToolOptions> options, ILogger<MediaPrograms> logger)
{
    /// <summary>Whether a program is installed.</summary>
    /// <param name="component">The component id, such as <see cref="EnvironmentDetector.Flite"/>.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Its path, or <see langword="null"/>.</returns>
    public async Task<string?> FindAsync(string component, CancellationToken cancellationToken) =>
        await environment.FindAsync(component, cancellationToken).ConfigureAwait(false) is { Found: true, ExecutablePath: { } path } ? path : null;

    /// <summary>Runs a program and fails with a user-facing message when it doesn't end well.</summary>
    /// <param name="component">The component id.</param>
    /// <param name="name">The program's name for messages, such as Flite.</param>
    /// <param name="start">What to run, with any program path: it is replaced by the detected one.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How it ended.</returns>
    /// <exception cref="WidgetException">The program is missing, didn't start, timed out or failed.</exception>
    public async Task<ProgramResult> RunAsync(string component, string name, ProgramStart start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        var path = await FindAsync(component, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"{name} isn't installed on this server.", EnvironmentDetector.Components.First(item => item.Id == component).Install);
        var isolation = await environment.FindAsync(EnvironmentDetector.NetworkIsolation, cancellationToken).ConfigureAwait(false) is { Found: true, ExecutablePath: { } cut } ? cut : null;
        ProgramResult result;
        try
        {
            result = await ToolProcess.RunProgramAsync(start with { Program = path, IsolationCommand = isolation, WorkRoot = options.Value.WorkFolder }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LogStartFailed(logger, exception, name);
            throw new WidgetException($"{name} didn't start.", "Check the Environment page; the server log has the details.");
        }

        if (result.TimedOut)
        {
            throw new WidgetException($"{name} took longer than {start.Timeout.TotalSeconds:0} seconds, so NeuRail stopped it.", "Try again; split long notes across more slides if it keeps happening.");
        }

        if (!result.Succeeded)
        {
            LogFailed(logger, name, result.ExitCode);
            throw new WidgetException($"{name} failed (exit code {result.ExitCode}).", "Check that it works on the server (Environment page); the server log has its exit code.");
        }

        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The media program {Program} didn't start")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string program);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The media program {Program} ended with exit code {ExitCode}")]
    private static partial void LogFailed(ILogger logger, string program, int exitCode);
}
