using NeuRail.Core.Validation;

namespace NeuRail.Engine;

/// <summary>
/// The rule-based recommendations that run after each step (R1.53): a slow step (FCH6001), an empty output (FCH6002)
/// and an output that only repeats its input (FCH6003). Each rule looks at the step's text only.
/// </summary>
internal static class StepAdvisor
{
    /// <summary>Inputs shorter than this aren't compared with the output, since short text repeats by chance.</summary>
    private const int MinRepeatedLength = 20;

    /// <summary>An output at most this much longer than an input it contains only repeats it.</summary>
    private const int MaxAddedLength = 10;

    /// <summary>Checks one finished step.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="inputs">The text of each value it received.</param>
    /// <param name="outputs">The text of each output it set, by port id.</param>
    /// <param name="elapsedMilliseconds">How long it ran; 0 for a cached step.</param>
    /// <param name="options">The engine's limits, with the slow-step threshold.</param>
    /// <returns>The recommendations, possibly none.</returns>
    public static IEnumerable<ValidationIssue> Advise(
        AnalyzedWidget widget, IReadOnlyList<string> inputs, IReadOnlyList<(string PortId, string Text)> outputs, long elapsedMilliseconds, EngineOptions options)
    {
        if (elapsedMilliseconds >= options.SlowStepSeconds * 1000L)
        {
            yield return ValidationIssue.Info(
                IssueCodes.SlowStep,
                $"{widget.Label} took {elapsedMilliseconds / 1000.0:0.#} seconds.",
                "If it's a model, try a smaller or local model, or send it less text; Run this step tries again from cached inputs.");
        }

        foreach (var (portId, text) in outputs)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                yield return ValidationIssue.Warning(
                    IssueCodes.EmptyOutput,
                    $"{widget.Label} sent nothing on \"{portId}\".",
                    "Check its inputs and properties: the widgets after it get empty text.");
            }
            else if (inputs.FirstOrDefault(input => Repeats(text, input)) is not null)
            {
                yield return ValidationIssue.Info(
                    IssueCodes.OutputRepeatsInput,
                    $"{widget.Label}'s output on \"{portId}\" only repeats its input.",
                    "If it's a model, the Echo test model repeats prompts: pick an Ollama or OpenAI-compatible credential for real answers. Otherwise the step may not be needed.");
            }
        }
    }

    private static bool Repeats(string output, string input)
    {
        var trimmed = input.Trim();
        return trimmed.Length >= MinRepeatedLength
            && output.Length - trimmed.Length <= MaxAddedLength
            && output.Contains(trimmed, StringComparison.Ordinal);
    }
}
