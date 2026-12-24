using NeuRail.Core.Data;
using NeuRail.Core.Validation;

namespace NeuRail.Engine;

/// <summary>
/// The rule-based recommendations that run after each step (R1.53): a slow step (FCH6001), an empty output (FCH6002)
/// an output that only repeats its input (FCH6003), and empty values in a table that cites its sources (FCH6004).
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
                    "If it's a model, the Echo test model repeats prompts: pick the credential of a real model (Ollama, Claude or an OpenAI-compatible server). Otherwise the step may not be needed.");
            }
        }
    }

    /// <summary>
    /// FCH6004: a table output whose cells cite their sources (Extract's) with empty values, which the sources didn't
    /// give (R2.11). Tables without sources, such as a database's, may be empty anywhere and aren't counted. FCH6005: a
    /// table output built from input tables, such as Calculate's, with empty values in the columns no input table has (its
    /// formulas'), because a cell they use is empty (DEC-075).
    /// </summary>
    /// <param name="widget">The step's widget.</param>
    /// <param name="inputs">The values it received.</param>
    /// <param name="outputs">The values of the outputs it set.</param>
    /// <returns>A warning per such table, possibly none.</returns>
    public static IEnumerable<ValidationIssue> AdviseTables(AnalyzedWidget widget, IReadOnlyList<object?> inputs, IReadOnlyList<object> outputs)
    {
        var known = inputs.OfType<Table>().SelectMany(table => table.Columns.Select(column => column.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var table in known.Count == 0 ? [] : outputs.OfType<Table>().Where(table => table.Sources is null))
        {
            var added = table.Columns.Select((column, c) => (column, c)).Where(pair => !known.Contains(pair.column.Name)).Select(pair => pair.c).ToList();
            var empty = table.Rows.Sum(row => added.Count(c => row[c] is null));
            if (empty > 0)
            {
                yield return ValidationIssue.Warning(
                    IssueCodes.EmptyResults,
                    $"{widget.Label}: {empty} of {added.Count * table.Rows.Count} results in \"{table.Name}\" are empty, because a cell they use is empty.",
                    "An empty cell gives an empty result, never 0. Fill the gaps in the source; rows kept without a match have empty cells too.");
            }
        }

        foreach (var issue in CitedTables(widget, outputs))
        {
            yield return issue;
        }
    }

    private static IEnumerable<ValidationIssue> CitedTables(AnalyzedWidget widget, IReadOnlyList<object> outputs)
    {
        foreach (var table in outputs.OfType<Table>().Where(table => table.Sources is not null))
        {
            // A column the widget looked values up for has a cited or an empty cell; one it filled itself (Extract's
            // document column) has neither.
            var empty = table.Rows.Sum(row => row.Count(cell => cell is null));
            var lookedUp = table.Columns.Where((_, c) => table.Sources!.Any(row => row[c] is not null) || table.Rows.Any(row => row[c] is null)).Count();
            var asked = lookedUp * table.Rows.Count;
            if (empty > 0)
            {
                yield return ValidationIssue.Warning(
                    IssueCodes.EmptyCitedValues,
                    $"{widget.Label}: {empty} of {asked} values in \"{table.Name}\" came back empty, because the documents didn't state them.",
                    "Empty values are never guessed. Check that the fields' descriptions match the documents' words, or fill the gaps by hand.");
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
