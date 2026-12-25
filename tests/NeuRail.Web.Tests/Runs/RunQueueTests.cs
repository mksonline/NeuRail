using NeuRail.Core.Model;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;

namespace NeuRail.Web.Tests.Runs;

/// <summary>
/// The run queue's caps (R8.17, DEC-156): how many runs run and how many may wait for a person, per user, workspace
/// and server; a run over a cap waits its turn; and who finds a live run (R8.16).
/// </summary>
public sealed class RunQueueTests
{
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Elsewhere = Guid.NewGuid();

    [Fact]
    public void Enqueue_RunWithAPlace_StartsAtOnce()
    {
        var queue = new RunQueue(new NeuRailLimits());
        using var run = Job("ada");
        Assert.Null(queue.TryHold(run));

        var waits = queue.Enqueue(run);

        Assert.Null(waits);
        Assert.Equal(RunPlace.Running, run.Place);
        Assert.Same(run, Next(queue));
        Assert.Null(queue.Waits(run));
    }

    [Fact]
    public void Enqueue_UserAtTheRunningCap_WaitsAndStartsWhenOneEnds()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        var first = Start(queue, Job("ada"));
        using var second = Job("ada");
        queue.TryHold(second);

        var waits = queue.Enqueue(second);
        var placeWhileItWaited = second.Place;
        Next(queue);
        var handedOutWhileItWaited = queue.Ready.TryRead(out _);
        queue.Release(first);

        Assert.Equal(RunWaits.User, waits);
        Assert.Equal(RunPlace.Waiting, placeWhileItWaited);
        Assert.False(handedOutWhileItWaited);
        Assert.Equal(RunPlace.Running, second.Place);
        Assert.Same(second, Next(queue));
    }

    [Fact]
    public void Enqueue_WorkspaceAtTheRunningCap_WaitsForTheWorkspaceAndAnotherWorkspaceStarts()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerWorkspace = 1 });
        using var first = Start(queue, Job("ada"));
        using var colleague = Job("cy");
        using var stranger = Job("eve", Elsewhere);
        queue.TryHold(colleague);
        queue.TryHold(stranger);

        Assert.Equal(RunWaits.Workspace, queue.Enqueue(colleague));
        Assert.Null(queue.Enqueue(stranger));
        Assert.Equal(RunWaits.Workspace, queue.Waits(colleague));
    }

    [Fact]
    public void Enqueue_ServerAtTheRunningCap_WaitsForTheServer()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRuns = 1 });
        using var first = Start(queue, Job("ada"));
        using var stranger = Job("eve", Elsewhere);
        queue.TryHold(stranger);

        Assert.Equal(RunWaits.Server, queue.Enqueue(stranger));
        Assert.Equal(RunPlace.Waiting, stranger.Place);
    }

    [Theory]
    [InlineData("ada", true, RunWaits.UserControlled)]
    [InlineData("cy", true, RunWaits.WorkspaceControlled)]
    [InlineData("eve", false, RunWaits.ServerControlled)]
    public void Enqueue_RunThatMayWaitOverACap_WaitsForAPlaceAmongThose(string user, bool sameWorkspace, string expected)
    {
        var queue = new RunQueue(new NeuRailLimits
        {
            MaxControlledRunsPerUser = 1,
            MaxControlledRunsPerWorkspace = user == "ada" ? 9 : 1,
            MaxControlledRuns = sameWorkspace ? 18 : 1,
        });
        using var first = Start(queue, Job("ada", mayWait: true));
        using var next = Job(user, sameWorkspace ? Home : Elsewhere, mayWait: true);
        using var plain = Job(user, sameWorkspace ? Home : Elsewhere);
        queue.TryHold(next);
        queue.TryHold(plain);

        // The run that may wait for a person waits; one that may not needs no such place and starts.
        Assert.Equal(expected, queue.Enqueue(next));
        Assert.Null(queue.Enqueue(plain));
    }

    [Fact]
    public void Enqueue_RunThatCanNotStart_DoesNotHoldUpOneThatCan()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        using var first = Start(queue, Job("ada"));
        using var blocked = Job("ada");
        using var colleague = Job("cy");
        queue.TryHold(blocked);
        queue.TryHold(colleague);

        Assert.Equal(RunWaits.User, queue.Enqueue(blocked));
        Assert.Null(queue.Enqueue(colleague));
        Assert.Equal(RunPlace.Running, colleague.Place);
    }

    [Fact]
    public void Release_SeveralRunsWaiting_StartsThemInTheOrderTheyCame()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRuns = 1 });
        var first = Start(queue, Job("ada"));
        using var second = Job("cy");
        using var third = Job("eve", Elsewhere);
        queue.TryHold(second);
        queue.TryHold(third);
        queue.Enqueue(second);
        queue.Enqueue(third);

        queue.Release(first);

        Assert.Equal((RunPlace.Running, RunPlace.Waiting), (second.Place, third.Place));
        Assert.Equal(2, queue.Count);
    }

    [Fact]
    public void Stop_RunThatWaits_LeavesTheLineAndTakesNoPlace()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        using var first = Start(queue, Job("ada"));
        using var waiting = Job("ada");
        queue.TryHold(waiting);
        queue.Enqueue(waiting);

        queue.Stop(waiting);

        // Its worker gets it only to write down that it never ran; the first run still has the user's one place.
        Assert.Equal(RunPlace.Ending, waiting.Place);
        Assert.True(waiting.Stopping.IsCancellationRequested);
        Assert.Same(waiting, Next(queue));
        Assert.Equal(RunPlace.Running, first.Place);
        Assert.Null(queue.Waits(waiting));
        Assert.Equal(RunPauseResult.NotRunning, queue.Pause(waiting));
    }

    [Fact]
    public void TryHold_UserHasAllTheirLiveRuns_IsRefusedAndAnotherUserIsNot()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxLiveRunsPerUser = 2, MaxRunningRunsPerUser = 1 });
        using var first = Start(queue, Job("ada"));
        using var second = Job("ada");
        using var third = Job("ada");
        using var colleague = Job("cy");
        using var namesake = Job("ada", Elsewhere);

        Assert.Null(queue.TryHold(second));
        Assert.Equal(RunRefusal.UserFull, queue.TryHold(third));
        Assert.Null(queue.TryHold(colleague));
        Assert.Null(queue.TryHold(namesake));
        Assert.Equal(4, queue.Count);
    }

    [Fact]
    public void TryHold_ServerKeepsAllTheRunsItLetsWait_IsRefusedUntilOneStarts()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxWaitingRuns = 2, MaxRunningRuns = 1 });
        var first = Start(queue, Job("ada"));
        using var second = Job("cy");
        using var third = Job("eve", Elsewhere);
        using var fourth = Job("dan", Elsewhere);
        queue.TryHold(second);
        queue.Enqueue(second);

        // A run still being saved counts as one that hasn't started.
        Assert.Null(queue.TryHold(third));
        Assert.Equal(RunRefusal.ServerFull, queue.TryHold(fourth));
        queue.Release(first);
        Assert.Null(queue.TryHold(fourth));
    }

    [Fact]
    public void TryHold_LineIsFullButTheRunHasAPlace_IsNotRefused()
    {
        // Security review M31: a line that one workspace's blocked runs filled must not keep another's run from a
        // free place. Only a run that would join the line is refused for it.
        var queue = new RunQueue(new NeuRailLimits { MaxWaitingRuns = 1, MaxRunningRunsPerUser = 1 });
        using var first = Start(queue, Job("ada"));
        using var blocked = Job("ada");
        using var oneMore = Job("ada");
        using var stranger = Job("eve", Elsewhere);
        queue.TryHold(blocked);
        queue.Enqueue(blocked);

        Assert.Equal(RunRefusal.ServerFull, queue.TryHold(oneMore));
        Assert.Null(queue.TryHold(stranger));
        Assert.Null(queue.Enqueue(stranger));
    }

    [Fact]
    public void Release_RunPausedByCommand_FreesThePlaceItKeptToItsEnd()
    {
        // The place a pause took among the runs that may wait for a person stays the run's after it continues
        // (DEC-156), and is free again when the run is over.
        var queue = new RunQueue(new NeuRailLimits { MaxControlledRunsPerUser = 1 });
        var run = Start(queue, Job("ada"));
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1)) { StopsAtBreakpoints = false };
        run.Attach(control);
        using var next = Job("ada", mayWait: true);
        queue.TryHold(next);
        Assert.Equal(RunPauseResult.Paused, queue.Pause(run));
        var whileItRuns = queue.Enqueue(next);

        queue.Release(run);

        Assert.Equal(RunWaits.UserControlled, whileItRuns);
        Assert.Equal(RunPlace.Running, next.Place);
        Assert.Same(next, Next(queue));
    }

    [Fact]
    public void Stop_RunWhoseRequestIsStillBeingSaved_NeverStartsWhenItIsPutInLine()
    {
        var queue = new RunQueue(new NeuRailLimits());
        using var run = Job("ada");
        queue.TryHold(run);

        queue.Stop(run);
        var waits = queue.Enqueue(run);

        // Its worker gets it only to write down that it never ran.
        Assert.Null(waits);
        Assert.Equal(RunPlace.Ending, run.Place);
        Assert.Same(run, Next(queue));
    }

    [Fact]
    public void Limits_ZeroOrLess_StillLetOneRunStart()
    {
        var queue = new RunQueue(new NeuRailLimits
        {
            MaxRunningRunsPerUser = 0,
            MaxRunningRunsPerWorkspace = -1,
            MaxRunningRuns = 0,
            MaxControlledRunsPerUser = 0,
            MaxControlledRunsPerWorkspace = 0,
            MaxControlledRuns = -5,
            MaxLiveRunsPerUser = 0,
            MaxWaitingRuns = 0,
        });
        using var run = Job("ada", mayWait: true);
        using var next = Job("ada");

        Assert.Null(queue.TryHold(run));
        Assert.Null(queue.Enqueue(run));
        Assert.Equal(RunRefusal.UserFull, queue.TryHold(next));
    }

    [Fact]
    public void Find_OnlyTheStarterInTheRunsWorkspace_FindsIt()
    {
        var queue = new RunQueue(new NeuRailLimits());
        using var run = Start(queue, Job("ada"));

        Assert.Same(run, queue.Find(Home, "ada", run.RunId));
        Assert.Same(run, queue.Find(Home, "ada", run.Id.ToString("D")));
        Assert.Null(queue.Find(Home, "cy", run.RunId));
        Assert.Null(queue.Find(Elsewhere, "ada", run.RunId));
        Assert.Null(queue.Find(Home, "ada", "not-an-id"));
        Assert.Null(queue.Find(Home, "ada", Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void Find_RunThatWasLetGo_FindsNothing()
    {
        var queue = new RunQueue(new NeuRailLimits());
        var run = Start(queue, Job("ada"));

        queue.Release(run);

        Assert.Null(queue.Find(Home, "ada", run.RunId));
        Assert.Equal(0, queue.Count);
        Assert.True(run.Feed.Completion.IsCompleted);
    }

    [Fact]
    public void States_OfAWorkspace_ShowOnlyItsRunsAndWhatEachWaitsFor()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        using var running = Start(queue, Job("ada"));
        using var waiting = Job("ada");
        using var theirs = Start(queue, Job("eve", Elsewhere));
        queue.TryHold(waiting);
        queue.Enqueue(waiting);

        var states = queue.States(Home);

        Assert.Equal(2, states.Count);
        Assert.Equal(new RunLive(null, false, "ada"), states[running.Id]);
        Assert.Equal(new RunLive(RunWaits.User, false, "ada"), states[waiting.Id]);
        Assert.DoesNotContain(theirs.Id, states.Keys);
    }

    [Fact]
    public void Pause_RunThatRuns_AsksItsControlAndTakesAPlaceAmongTheRunsThatMayWait()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxControlledRunsPerUser = 1 });
        using var run = Start(queue, Job("ada"));
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1)) { StopsAtBreakpoints = false };
        run.Attach(control);
        using var next = Job("ada", mayWait: true);
        queue.TryHold(next);

        var result = queue.Pause(run);

        // The paused run keeps the user's one such place: the next run that may wait for a person waits for it.
        Assert.Equal(RunPauseResult.Paused, result);
        Assert.True(run.MayWait);
        Assert.Equal(RunWaits.UserControlled, queue.Enqueue(next));
    }

    [Fact]
    public void Pause_NoPlaceFreeAmongTheRunsThatMayWait_IsRefusedAndTheRunGoesOn()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxControlledRunsPerUser = 1 });
        using var held = Start(queue, Job("ada", mayWait: true));
        using var run = Start(queue, Job("ada"));
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1)) { StopsAtBreakpoints = false };
        run.Attach(control);

        var result = queue.Pause(run);

        Assert.Equal(RunPauseResult.NoPlace, result);
        Assert.False(run.MayWait);
    }

    [Fact]
    public void Pause_RunThatHasNotStartedOrHasNoControl_IsNotRunning()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        using var started = Start(queue, Job("ada"));
        using var waiting = Job("ada");
        queue.TryHold(waiting);
        var held = queue.Pause(waiting);
        queue.Enqueue(waiting);

        Assert.Equal(RunPauseResult.NotRunning, held);
        Assert.Equal(RunPauseResult.NotRunning, queue.Pause(waiting));
        Assert.Equal(RunPauseResult.NotRunning, queue.Pause(started));
        Assert.False(started.MayWait);
    }

    [Fact]
    public void Pause_RunWhoseControlIsOver_IsNotRunningAndTakesNoPlace()
    {
        var queue = new RunQueue(new NeuRailLimits());
        using var run = Start(queue, Job("ada"));
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));
        run.Attach(control);
        control.Stop();

        Assert.Equal(RunPauseResult.NotRunning, queue.Pause(run));
        Assert.False(run.MayWait);
    }

    [Fact]
    public void StopAll_EveryLiveRun_IsStoppedAsCutShortByTheServer()
    {
        var queue = new RunQueue(new NeuRailLimits { MaxRunningRunsPerUser = 1 });
        using var running = Start(queue, Job("ada"));
        using var waiting = Job("ada");
        queue.TryHold(waiting);
        queue.Enqueue(waiting);

        queue.StopAll();

        Assert.All([running, waiting], run => Assert.True(run.Stopping.IsCancellationRequested && run.Interrupted));
        Assert.Equal(RunPlace.Ending, waiting.Place);
    }

    [Fact]
    public async Task StopProjectAsync_RunsOfTheProject_AreStoppedAndOthersGoOn()
    {
        var queue = new RunQueue(new NeuRailLimits());
        using var mine = Start(queue, Job("ada"));
        using var other = Start(queue, Job("ada"));

        await queue.StopProjectAsync(Home, mine.ProjectId, TimeSpan.FromMilliseconds(20));

        Assert.True(mine.Stopping.IsCancellationRequested);
        Assert.False(mine.Interrupted);
        Assert.False(other.Stopping.IsCancellationRequested);
    }

    private static RunJob Job(string user, Guid? workspace = null, bool mayWait = false)
    {
        var workflow = new WorkflowDocument { Id = "main", Name = "Main" };
        return new RunJob(Guid.NewGuid(), workspace ?? Home, Guid.NewGuid(), new RunActor(user, false, RunTriggers.Editor), workflow, null, RunRequest.Of(new RunRequestDto(workflow)))
        {
            MayWait = mayWait,
        };
    }

    // A run that has its place and that the worker has taken.
    private static RunJob Start(RunQueue queue, RunJob job)
    {
        Assert.Null(queue.TryHold(job));
        Assert.Null(queue.Enqueue(job));
        Assert.Same(job, Next(queue));
        return job;
    }

    private static RunJob? Next(RunQueue queue) => queue.Ready.TryRead(out var job) ? job : null;
}
