using NeuRail.Core.Model;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A live run that no worker has: it holds a place in the queue as an accepted run does while its request is saved,
/// and has a control that waits at nothing. Its starter finds it; nobody else does. Disposing it lets it go.
/// </summary>
internal sealed class HeldRun : IDisposable
{
    private readonly RunQueue _queue;

    private HeldRun(RunQueue queue, RunJob job, RunControl control)
    {
        _queue = queue;
        Job = job;
        Control = control;
    }

    /// <summary>The run.</summary>
    public RunJob Job { get; }

    /// <summary>The run's control: not paused, asking nothing.</summary>
    public RunControl Control { get; }

    /// <summary>The run's id as the endpoints take it.</summary>
    public string RunId => Job.RunId;

    /// <summary>Holds a run of a user in the queue.</summary>
    public static HeldRun Hold(IServiceProvider services, Guid workspaceId, string userId)
    {
        var queue = services.GetRequiredService<RunQueue>();
        var workflow = new WorkflowDocument { Id = "main", Name = "Main" };
        var job = new RunJob(Guid.NewGuid(), workspaceId, Guid.NewGuid(), new RunActor(userId, true, RunTriggers.Editor), workflow, null, RunRequest.Of(new RunRequestDto(workflow)));
        Assert.Null(queue.TryHold(job));
        var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));
        job.Attach(control);
        return new HeldRun(queue, job, control);
    }

    /// <inheritdoc />
    public void Dispose() => _queue.Release(Job);
}
