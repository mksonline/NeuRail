using System.Collections.Concurrent;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Runs;

/// <summary>
/// Takes accepted runs from the <see cref="RunQueue"/> and runs each in a scope of its own (R8.9). The scope's
/// workspace is set from the saved request before anything else is resolved in it, so every query of the run is scoped
/// to that workspace; no request reaches such a scope. Runs go side by side, as they did when each ran in its request.
/// When the server stops, the runs still going are stopped and say so (R8.15).
/// </summary>
/// <param name="queue">The accepted runs.</param>
/// <param name="scopes">Makes each run's scope.</param>
/// <param name="lifetime">Says when the application starts to stop.</param>
/// <param name="logger">Logs runs that outlast the server's shutdown.</param>
internal sealed class RunWorker(RunQueue queue, IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILogger<RunWorker> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The web server stops before this service and waits for open run streams, which end only with their runs:
        // so runs are stopped as soon as the application starts to stop (security review M29).
        using var stopping = lifetime.ApplicationStopping.Register(StopAll);
        try
        {
            await foreach (var job in queue.Waiting.ReadAllAsync(stoppingToken))
            {
                _running[job.Id] = Task.Run(() => RunAsync(job), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        // The server stops: every run still waiting or running ends here, marked as cut short, and is stored.
        StopAll();

        while (queue.Waiting.TryRead(out var waiting))
        {
            _running[waiting.Id] = Task.Run(() => RunAsync(waiting), CancellationToken.None);
        }

        var all = Task.WhenAll(_running.Values);
        if (await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(20), CancellationToken.None)) != all)
        {
            RunExecutionLog.StillRunning(logger, _running.Count);
        }
    }

    // Every run that waits or runs is stopped and marked as cut short by the server.
    private void StopAll()
    {
        foreach (var job in queue.Live())
        {
            job.Stop(interrupted: true);
        }
    }

    /// <summary>Runs one accepted request in its own scope and lets it go from the queue once it is stored.</summary>
    /// <param name="job">The run.</param>
    /// <returns>A task that completes when the run is over.</returns>
    internal async Task RunAsync(RunJob job)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<RunWorkspace>().Set(job.WorkspaceId);
            await scope.ServiceProvider.GetRequiredService<RunExecution>().RunAsync(job);
        }
        catch (Exception exception)
        {
            // A scope that can't be made or closed must not end the worker; the run is let go.
            RunExecutionLog.Failed(logger, exception, job.Id, job.ProjectId);
        }
        finally
        {
            queue.Release(job);
            _running.TryRemove(job.Id, out _);
        }
    }
}
