using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Security;

namespace NeuRail.Engine;

/// <summary>
/// How a step's outcome becomes what the browser sees: the run events for it, values as text, previews cut and
/// redacted, and a key's value removed from outputs. Trace entries go live through <see cref="RunState.Trace"/>.
/// </summary>
internal static class StepReport
{
    /// <summary>The events for an executed widget's outcome, recording a failure in the run's state.</summary>
    /// <param name="state">The run.</param>
    /// <param name="widget">The widget.</param>
    /// <param name="frame">The frame the widget ran in, or <see langword="null"/>.</param>
    /// <param name="outcome">How its execution ended.</param>
    /// <returns>The events, in order.</returns>
    public static IEnumerable<RunEvent> Events(RunState state, AnalyzedWidget widget, FrameInfo? frame, WidgetOutcome outcome)
    {
        if (outcome.Status == RunStatus.Cancelled)
        {
            state.End = RunStatus.Cancelled;
            yield break;
        }

        if (outcome.Status == RunStatus.Failed)
        {
            foreach (var issue in outcome.Advice)
            {
                yield return new IssueRaised(widget.Id, issue);
            }

            yield return outcome.Failure!;
            state.Stopped.Add(widget.Id);
            if (!widget.Outgoing.Any(link => link.Continues))
            {
                state.Stop(frame);
            }

            yield break;
        }

        yield return outcome.Succeeded!;
        foreach (var result in outcome.Published)
        {
            yield return result;
        }

        foreach (var issue in outcome.Advice)
        {
            yield return new IssueRaised(widget.Id, issue);
        }
    }

    /// <summary>The value as text (converted when it isn't text); empty when the data type has no text form.</summary>
    /// <param name="dataTypes">The data types and their converters.</param>
    /// <param name="value">The value.</param>
    /// <param name="dataType">Its data type id.</param>
    /// <returns>The text.</returns>
    public static string Text(DataTypeRegistry dataTypes, object value, string dataType) =>
        value as string ?? dataTypes.FindConverter(dataType, BuiltInDataTypes.Text.Id)?.Convert(value) as string ?? string.Empty;

    /// <summary>The text redacted, then cut to <paramref name="length"/> characters without splitting a character.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The longest preview.</param>
    /// <returns>The preview, with "…" when it was cut.</returns>
    public static string Preview(string text, int length)
    {
        text = SecretText.Redact(text);
        return text.Length <= length ? text : Cut(text, length);
    }

    /// <summary>The start of a text that is too long, with "…"; a pair of surrogates isn't cut in two.</summary>
    /// <param name="text">The text, longer than <paramref name="length"/>.</param>
    /// <param name="length">How much to keep.</param>
    /// <returns>The start.</returns>
    public static string Cut(string text, int length)
    {
        if (char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return string.Concat(text.AsSpan(0, length), "…");
    }

    /// <summary>Replaces the run's known secrets in a step's text outputs, so a key never travels downstream.</summary>
    /// <param name="outputs">What the step set, by port id.</param>
    /// <param name="secrets">The key values the run filled in.</param>
    public static void RedactOutputs(Dictionary<string, object> outputs, IReadOnlyCollection<string> secrets)
    {
        if (secrets.Count == 0)
        {
            return;
        }

        foreach (var (port, value) in outputs.ToList())
        {
            if (value is string text)
            {
                outputs[port] = SecretText.Redact(text, secrets);
            }
        }
    }
}
