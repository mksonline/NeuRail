using System.Runtime.CompilerServices;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// Runs frames (DEC-074, AR-F23): a frame's owner gives the items, its members run once per item, and the owner gets
/// the results and runs its own step. A repeat runs round after round (R3.2), and an owner that calls its helpers runs
/// them inside its own step (DEC-145). The members' steps themselves are the runner's
/// (<see cref="WorkflowRunner.RunStepAsync"/>).
/// </summary>
/// <param name="runner">The runner, for the steps of a frame's members and the wait before the owner.</param>
/// <param name="steps">Executes the owner's step.</param>
/// <param name="dataTypes">The data types, to measure the results as text.</param>
/// <param name="options">The limits.</param>
/// <param name="logger">The engine's logger.</param>
internal sealed class FrameRunner(WorkflowRunner runner, StepExecutor steps, DataTypeRegistry dataTypes, EngineOptions options, ILogger logger)
{
    /// <summary>
    /// Runs a frame (DEC-074): asks its owner for the items, runs the members once per item between
    /// <see cref="IterationStarted"/> and <see cref="IterationCompleted"/>, hands the owner the results and runs the owner's
    /// lifecycle. Items run one at a time; a failed item fails the owner unless it continues when an item fails.
    /// </summary>
    /// <param name="state">The run.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The frame's events, as they happen.</returns>
    public async IAsyncEnumerable<RunEvent> RunAsync(RunState state, FrameInfo frame, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        if (WorkflowRunner.SkipFor(state, owner, WorkflowRunner.Incoming(owner)) is { } skip)
        {
            foreach (var step in SkipFrame(state, frame, skip))
            {
                yield return step;
            }

            yield break;
        }

        await foreach (var step in runner.GateBeforeAsync(state, owner, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        if (state.End is not null)
        {
            yield break;
        }

        yield return new WidgetStarted(owner.Id);
        state.WidgetRuns++;
        var run = StepExecutor.RunInfoFor(state, owner.Id);
        if (frame.CallsHelpers)
        {
            await foreach (var step in RunCallingOwnerAsync(state, frame, run, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }

            yield break;
        }

        var ownerContext = steps.OwnerContext(owner, state, run);
        var (items, refused) = GetItems(frame, ownerContext, state);
        if (refused is not null)
        {
            foreach (var step in StepReport.Events(state, owner, frame: null, refused))
            {
                yield return step;
            }

            yield break;
        }

        // A repeat (R3.2) runs round after round: its first item comes from GetItems, the next from its decision.
        var repeat = frame.Contract as IRepeatFrameWidget;
        var count = repeat is null ? items!.Count : Rounds(repeat);
        var item = items!.Count > 0 ? items[0] : null;
        var results = new List<FrameItemResult>(count);
        var resultType = owner.Descriptor.Inputs.First(port => port.Id == frame.Contract.ResultInput.Id).DataType;
        long resultCharacters = 0;
        for (var index = 0; index < count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state.End = RunStatus.Cancelled;
                yield break;
            }

            // The steps inside work on what reached the owner, so they take its label before they run (DEC-144). A
            // repeat's next item comes out of the round before, so what labelled that round counts too.
            StepLabels.Set(owner, state, repeat is null ? ownerContext.Sensitivity : Labels.Max(ownerContext.Sensitivity, StepLabels.Upstream(owner, state)));
            await foreach (var step in RunItemAsync(state, frame, frame.Order, repeat is null ? items[index] : item!, index, results, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }

            if (state.End is not null)
            {
                yield break;
            }

            // The results are held until the last item, so their size is capped like one output's (security review).
            var result = results[^1].Value;
            resultCharacters += result is null ? 0 : Text(result, resultType).Length;
            if (resultCharacters > options.MaxOutputCharacters)
            {
                EndItems(state, frame);
                var tooLarge = WidgetOutcome.Failed(
                    owner,
                    $"{owner.Label}: the results of {index + 1} items passed {options.MaxOutputCharacters:N0} characters, the most one step may give.",
                    "Make each item's result shorter, or give the frame fewer items.");
                foreach (var step in StepReport.Events(state, owner, frame: null, tooLarge))
                {
                    yield return step;
                }

                yield break;
            }

            if (state.ItemFailed && !frame.Contract.ContinueWhenItemFails)
            {
                EndItems(state, frame);
                var failed = WidgetOutcome.Failed(owner, $"{owner.Label}: item {index + 1} of {items.Count} failed.", "Fix the step that failed, or turn on \"Continue when an item fails\".");
                foreach (var step in StepReport.Events(state, owner, frame: null, failed))
                {
                    yield return step;
                }

                yield break;
            }

            if (state.ItemFailed)
            {
                yield return new IssueRaised(owner.Id, ValidationIssue.Warning(
                    IssueCodes.SourceFailedContinued,
                    $"{owner.Label} went on without item {index + 1}, which failed.",
                    "Fix the step that failed, or turn off \"Continue when an item fails\" so a failed item stops the run."));
            }

            if (repeat is null)
            {
                continue;
            }

            // After each round, the last one too (its verdict counts), the owner decides live, its trace lines streaming,
            // whether another one runs (DEC-094).
            var decided = new StrongBox<RoundDecision>();
            var deciding = new StrongBox<WidgetOutcome>();
            await foreach (var step in WorkflowRunner.LiveAsync(state, () => DecideAsync(owner, repeat, ownerContext, results, decided, state, cancellationToken), deciding).ConfigureAwait(false))
            {
                yield return step;
            }

            if (deciding.Value!.Status != RunStatus.Succeeded)
            {
                EndItems(state, frame);
                if (deciding.Value.Status == RunStatus.Cancelled)
                {
                    state.End = RunStatus.Cancelled;
                    yield break;
                }

                foreach (var step in StepReport.Events(state, owner, frame: null, deciding.Value))
                {
                    yield return step;
                }

                yield break;
            }

            if (decided.Value!.Stop || index + 1 >= count)
            {
                break;
            }

            item = decided.Value.NextItem ?? results[^1].Item;
        }

        EndItems(state, frame);
        frame.Contract.Collect(results);
        var outcome = new StrongBox<StepResult>();
        await foreach (var step in runner.ExecuteLiveAsync(state, owner, run, loopKey: null, outcome, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        foreach (var step in StepReport.Events(state, owner, frame: null, outcome.Value!.Outcome))
        {
            yield return step;
        }
    }

    /// <summary>Runs one helper for one task, inside its owner's step: an item of the frame with one widget in it.</summary>
    /// <param name="state">The run.</param>
    /// <param name="frame">The owner's frame.</param>
    /// <param name="helper">The helper.</param>
    /// <param name="task">The task.</param>
    /// <param name="index">The task's position among the owner's tasks.</param>
    /// <param name="results">The list the task's result is added to, unless the run ends.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The helper's events, as they happen.</returns>
    public async IAsyncEnumerable<RunEvent> RunHelperAsync(
        RunState state, FrameInfo frame, AnalyzedWidget helper, string task, int index, List<FrameItemResult> results, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        frame.Called.Add(helper);
        try
        {
            await foreach (var step in RunItemAsync(state, frame, [helper], task, index, results, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }
        }
        finally
        {
            EndItems(state, frame);
        }
    }

    /// <summary>
    /// Runs the owner of a frame that calls its helpers itself (R7.10, DEC-145): its lifecycle starts at once, and each
    /// helper runs inside it when the owner asks (<see cref="FrameCalls"/>). Helpers it never asked are not taken.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> RunCallingOwnerAsync(RunState state, FrameInfo frame, RunInfo run, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        var outcome = new StrongBox<StepResult>();
        await foreach (var step in runner.ExecuteLiveAsync(state, owner, run, loopKey: null, outcome, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        EndItems(state, frame);
        if (outcome.Value!.Outcome.Status != RunStatus.Cancelled)
        {
            foreach (var member in frame.Members.Where(member => !frame.Called.Contains(member)))
            {
                state.NotTaken.Add(member.Id);
                yield return new WidgetSkipped(member.Id, $"{owner.Label} didn't ask it.") { Kind = SkipKind.NotTaken };
            }
        }

        foreach (var step in StepReport.Events(state, owner, frame: null, outcome.Value.Outcome))
        {
            yield return step;
        }
    }

    // A skipped frame's widgets inside are skipped the same way, so none of them looks as if it were still waiting.
    private static IEnumerable<RunEvent> SkipFrame(RunState state, FrameInfo frame, WidgetSkipped skip)
    {
        var notTaken = skip.Kind == SkipKind.NotTaken;
        foreach (var widget in frame.Order.Prepend(frame.Owner))
        {
            (notTaken ? state.NotTaken : state.Stopped).Add(widget.Id);
            yield return skip with { WidgetId = widget.Id };
        }

        if (!notTaken)
        {
            state.Fail(frame: null);
        }
    }

    /// <summary>
    /// Runs a frame's members, or the one helper its owner called, for one item, between <see cref="IterationStarted"/> and <see cref="IterationCompleted"/>,
    /// and adds the item's result to <paramref name="results"/>; when the run must end, it adds none.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> RunItemAsync(
        RunState state, FrameInfo frame, IReadOnlyList<AnalyzedWidget> members, object item, int index, List<FrameItemResult> results, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        var itemType = owner.Descriptor.Outputs.First(port => port.Id == frame.Contract.ItemOutput.Id).DataType;
        var called = frame.CallsHelpers ? members[0] : null;
        yield return new IterationStarted(frame.Id, index) { WidgetId = called?.Id };
        ResetMembers(state, frame);
        state.Outputs[(owner.Id, frame.Contract.ItemOutput.Id)] = item;
        state.References.EnterItem(Text(item, itemType), index);
        state.LoopKey = $"{frame.Id}#{index}";
        state.ItemIndex = index;
        state.ItemFailed = false;
        long? input = null, output = null;
        string? problem = null;
        foreach (var member in members)
        {
            await foreach (var step in runner.RunStepAsync(state, member, frame, cancellationToken).ConfigureAwait(false))
            {
                // The item's tokens, for a repeat's budget (DEC-094), summed from its steps' events.
                if (((step as WidgetSucceeded)?.Usage ?? (step as WidgetFailed)?.Usage) is { } usage)
                {
                    input = usage.InputTokens is { } i ? (input ?? 0) + i : input;
                    output = usage.OutputTokens is { } o ? (output ?? 0) + o : output;
                }

                // A called helper that fails has failed its task, whatever its links say about going on (DEC-145).
                state.ItemFailed |= called is not null && step is WidgetFailed;
                problem ??= step switch
                {
                    WidgetFailed failed => failed.Recommendation is null ? failed.Message : $"{failed.Message} {failed.Recommendation}",
                    WidgetSkipped { Kind: SkipKind.Blocked } blocked => blocked.Reason,
                    _ => null,
                };
                yield return step;
            }

            if (state.End is not null)
            {
                yield return new IterationCompleted(frame.Id, index, RunStatus.Cancelled);
                yield break;
            }
        }

        var status = state.ItemFailed ? RunStatus.Failed : RunStatus.Succeeded;
        var result = owner.Incoming.FirstOrDefault(link => (called is null ? frame.Contains(link.From) : link.From == called) && link.ToPort.Id == frame.Contract.ResultInput.Id) is { } back
            && state.Outputs.TryGetValue((back.From.Id, back.FromPort.Id), out var value)
                ? back.Converter is null ? value : back.Converter.Convert(value)
                : null;
        results.Add(new FrameItemResult(index, item, status, state.ItemFailed ? null : result)
        {
            Usage = input is null && output is null ? null : new ModelUsage(input, output),
            Problem = state.ItemFailed ? problem : null,
        });
        yield return new IterationCompleted(frame.Id, index, status);
    }

    // A repeat's rounds: what it asks for, at least 1, never past the frame caps (checked with its items).
    private int Rounds(IRepeatFrameWidget repeat) => Math.Clamp(repeat.MaxRounds, 1, Math.Max(options.MaxItemsPerFrame, 1));

    // A repeat's decision after a round; a failure fails the owner the way a failed GetItems does.
    private async Task<WidgetOutcome> DecideAsync(
        AnalyzedWidget owner, IRepeatFrameWidget repeat, RunWidgetContext context, IReadOnlyList<FrameItemResult> rounds, StrongBox<RoundDecision> decided,
        RunState state, CancellationToken cancellationToken)
    {
        try
        {
            decided.Value = await repeat.AfterRoundAsync(context, rounds, cancellationToken).ConfigureAwait(false);
            return new WidgetOutcome(RunStatus.Succeeded);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return WidgetOutcome.Cancelled;
        }
        catch (WidgetException exception)
        {
            return WidgetOutcome.Failed(owner, exception, state.References.Secrets);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unexpected(owner, state, exception);
        }
    }

    /// <summary>Asks a frame's owner for its items and checks them against the caps (FCH4009).</summary>
    private (IReadOnlyList<object>? Items, WidgetOutcome? Refused) GetItems(FrameInfo frame, RunWidgetContext context, RunState state)
    {
        IReadOnlyList<object> items;
        try
        {
            items = frame.Contract.GetItems(context);
        }
        catch (WidgetException exception)
        {
            return (null, WidgetOutcome.Failed(frame.Owner, exception, state.References.Secrets));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, Unexpected(frame.Owner, state, exception));
        }

        // A repeat is checked for every round it may run, not only its first item.
        var count = frame.Contract is IRepeatFrameWidget repeat ? Math.Max(repeat.MaxRounds, 1) : items.Count;
        string? problem = null;
        if (count > options.MaxItemsPerFrame)
        {
            problem = $"{frame.Owner.Label} has {count:N0} items, but a run can repeat a frame at most {options.MaxItemsPerFrame:N0} times.";
        }
        else if (state.WidgetRuns + ((long)count * frame.Order.Count) > options.MaxWidgetRunsPerRun)
        {
            problem = $"{frame.Owner.Label}'s {count:N0} items would run {(long)count * frame.Order.Count:N0} steps, but a run can have at most {options.MaxWidgetRunsPerRun:N0}.";
        }

        return problem is null
            ? (items, null)
            : (null, WidgetOutcome.Refused(
                frame.Owner,
                IssueCodes.TooManyItems,
                problem,
                "Give it a shorter list, or ask an administrator to raise the limit on a loop's items or on a run's widget runs."));
    }

    // An owner's own code failed outside its step: logged under a reference, which is all the run shows.
    private WidgetOutcome Unexpected(AnalyzedWidget owner, RunState state, Exception exception)
    {
        var reference = Guid.NewGuid().ToString("N")[..8];
        EngineLog.ItemsFailed(logger, exception, state.RunId, owner.Descriptor.TypeId, owner.Id, reference);
        return WidgetOutcome.Failed(owner, $"{owner.Descriptor.Name} failed unexpectedly (reference: {reference}).", "Try again. If it keeps failing, give this reference to whoever runs this NeuRail server.");
    }

    // Each item starts clean: no outputs, failures or not-taken marks from the item before.
    private static void ResetMembers(RunState state, FrameInfo frame)
    {
        foreach (var member in frame.Members)
        {
            state.Stopped.Remove(member.Id);
            state.NotTaken.Remove(member.Id);
            foreach (var port in member.Descriptor.Outputs)
            {
                state.Outputs.Remove((member.Id, port.Id));
            }
        }
    }

    // After the last item, nothing inside the frame stays readable outside it: only the owner's results.
    private static void EndItems(RunState state, FrameInfo frame)
    {
        ResetMembers(state, frame);
        state.Outputs.Remove((frame.Owner.Id, frame.Contract.ItemOutput.Id));
        state.References.LeaveItem();
        state.LoopKey = null;
        state.ItemIndex = null;
    }

    private string Text(object value, string dataType) => StepReport.Text(dataTypes, value, dataType);
}
