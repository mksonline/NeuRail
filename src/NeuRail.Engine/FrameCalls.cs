using System.Threading.Channels;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// The helpers of a frame whose owner calls them (R7.10, DEC-145), for the owner's one step. A call runs the member as a
/// real step inside the owner's: the owner waits for it, so the run's state still has one writer at a time. Before it, the
/// owner's label goes down to the member; after it, the member's goes up to the owner, before the owner sees the answer.
/// </summary>
/// <param name="state">The run.</param>
/// <param name="frame">The owner's frame.</param>
/// <param name="context">The owner's context.</param>
/// <param name="run">Runs one member for one task: the task's position, the member and the task; the result is added to the list, unless the run ends.</param>
/// <param name="maxCalls">The most tasks one frame may give.</param>
/// <param name="maxWidgetRuns">The most steps the run may have.</param>
/// <param name="stopped">The run's own token: a member's time isn't the owner's.</param>
internal sealed class FrameCalls(
    RunState state,
    FrameInfo frame,
    RunWidgetContext context,
    Func<int, AnalyzedWidget, string, List<FrameItemResult>, IAsyncEnumerable<RunEvent>> run,
    int maxCalls,
    int maxWidgetRuns,
    CancellationToken stopped) : IFrameHelpers
{
    private int _calls;
    private int _busy;
    private bool _ended;

    /// <inheritdoc />
    public IReadOnlyList<FrameHelper> All { get; } = [.. frame.Members.Select(member => new FrameHelper(member.Id, member.Label, PurposeOf(member, state.Options.Agents))
    {
        HasTools = member.Descriptor.MayAsk(member.Node.Properties, state.Options.Agents)
            || member.LinkedAgents().Any(name => Core.Model.AgentDefinition.Find(state.Options.Agents, name) is { HasTools: true }),
    })];

    // What the widget says it is for, else what the agent it names is for (DEC-172), else what the agent linked to it,
    // such as a Hub's, is for (DEC-173).
    private static string? PurposeOf(AnalyzedWidget member, IReadOnlyList<Core.Model.AgentDefinition> agents) =>
        (member.Widget as IFrameHelperWidget)?.Purpose is { Length: > 0 } own ? own
        : member.Descriptor.NamedAgents(member.Node.Properties).Select(named => named.Name).Concat(member.LinkedAgents())
            .Select(name => Core.Model.AgentDefinition.Find(agents, name)?.Purpose).FirstOrDefault(purpose => !string.IsNullOrWhiteSpace(purpose));

    /// <summary>Ends the owner's step: nothing can be called any more.</summary>
    public void End() => _ended = true;

    /// <inheritdoc />
    public async Task<FrameItemResult> AskAsync(string helperId, string task, CallBudget budget, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(budget);
        cancellationToken.ThrowIfCancellationRequested();
        var member = frame.Members.Find(candidate => candidate.Id == helperId)
            ?? throw new ArgumentException($"The frame of {frame.Owner.Label} holds no helper \"{helperId}\".", nameof(helperId));
        if (_ended || state.Live is not { } live)
        {
            throw new InvalidOperationException("Helpers can be called only while their owner's step runs.");
        }

        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            throw new InvalidOperationException("One helper works at a time.");
        }

        try
        {
            return await RunAsync(member, task, budget, live).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task<FrameItemResult> RunAsync(AnalyzedWidget member, string task, CallBudget budget, ChannelWriter<RunEvent> live)
    {
        if (_calls >= maxCalls || state.WidgetRuns >= maxWidgetRuns)
        {
            throw new WidgetException(
                $"{frame.Owner.Label} can't give another task: the run has reached its limit of {(_calls >= maxCalls ? maxCalls : maxWidgetRuns):N0} {(_calls >= maxCalls ? "tasks for one frame" : "steps")}.",
                "Ask for less at once, or ask an administrator to raise the limit.")
            { Code = IssueCodes.TooManyItems };
        }

        var results = new List<FrameItemResult>(1);
        context.Timeout?.Pause();
        state.HelperBudget = budget;
        if (context.Sensitivity is { } label)
        {
            state.Labels[frame.Owner.Id] = label;
        }

        try
        {
            await foreach (var step in run(_calls++, member, task, results).ConfigureAwait(false))
            {
                live.TryWrite(step);
            }
        }
        finally
        {
            state.HelperBudget = null;
            if (state.Labels.TryGetValue(member.Id, out var raised))
            {
                context.Reads.Raise(raised);
            }

            context.Timeout?.Resume();
        }

        if (state.End is not null)
        {
            stopped.ThrowIfCancellationRequested();
            throw new OperationCanceledException(stopped);
        }

        var result = results[0];
        if (result.Status != RunStatus.Succeeded)
        {
            live.TryWrite(new IssueRaised(frame.Owner.Id, ValidationIssue.Warning(
                IssueCodes.SourceFailedContinued,
                $"{frame.Owner.Label} went on without an answer from {member.Label}, which failed.",
                $"Fix {member.Label}, then run again.")));
        }

        return result;
    }
}
