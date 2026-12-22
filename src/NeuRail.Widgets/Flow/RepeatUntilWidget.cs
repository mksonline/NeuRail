using System.Globalization;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Expressions;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Corrections = NeuRail.Core.Artifacts.Overrides;

namespace NeuRail.Widgets.Flow;

/// <summary>
/// Repeats the widgets inside its frame until a condition holds (R3.2, Q13, DEC-094), like For Each but round after
/// round: Input feeds the first round's Item, and each later round gets the round before's result. The frame's last
/// widget links back into Result. After each round the condition is checked: an expression over <c>result</c>,
/// <c>previous</c>, <c>round</c> and <c>tokens</c>, or plain words a model judges yes or no with a reason, kept as a
/// decision the user can confirm or override in the Decisions tab. It stops early when a round changes nothing, never
/// runs more than Max rounds (at most 10) and stops when the token budget is spent. Final result is the last round's or
/// the best one by an expression; Rounds lists every round. A draft runs one round (DEC-089).
/// </summary>
[Widget(TypeId, "Repeat Until", "Flow", Icon = "Loop", Keywords = "loop, retry, iterate, while, frame, judge", DraftProfile = "one round",
    Description = "Repeats the widgets in its frame until a condition holds, an expression or words a model judges, at most a few rounds.")]
public sealed class RepeatUntilWidget : WidgetBase, IRepeatFrameWidget
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.repeat-until";

    /// <summary>The most rounds it may be set to.</summary>
    public const int RoundsLimit = 10;

    /// <summary>The subject its decisions and round results are kept under.</summary>
    public const string Subject = "rounds";

    private readonly List<Round> _rounds = [];
    private readonly RepeatJudge _judge = new();
    private int _maxRounds = 1;

    /// <summary>The first round's item.</summary>
    [Input("Input", Required = false, Description = "What the first round works on, such as a draft to improve.")]
    public Input<string> Input { get; } = new();

    /// <summary>The frame's last widget links here, once per round.</summary>
    [Input("Result", Required = false, Description = "Link the frame's last widget here.")]
    public Input<string> Result { get; } = new();

    /// <summary>The round's item: Input in the first round, then the round before's result.</summary>
    [Output("Item", Description = "Input in the first round, then the round before's result, for the first widget inside the frame.")]
    public Output<string> Item { get; } = new();

    /// <summary>The result it returns: the last round's, or the best one's.</summary>
    [Output("Final result", Description = "The last round's result, or the best one's.")]
    public Output<string> Final { get; } = new();

    /// <summary>One row per round: whether it met the condition, why, its score, tokens and result.</summary>
    [Output("Rounds", Description = "One row per round: met, reason, score, tokens and result.")]
    public Output<Table> Rounds { get; } = new();

    /// <summary>How the condition is checked.</summary>
    [Property("Stop when", Description = "An expression, or plain words a model judges after each round.")]
    public StopCondition StopWhen { get; set; } = StopCondition.Expression;

    /// <summary>The stop condition as an expression.</summary>
    [Property("Condition", Placeholder = "e.g. len(result) < 2000",
        Description = "True stops. It reads result (this round's), previous (the round before's), round and tokens.")]
    public string? Condition { get; set; }

    /// <summary>The stop condition in plain words.</summary>
    [Property("Condition in words", Editor = Editors.MultilineText, Placeholder = "e.g. every claim cites a contract",
        Description = "A model judges each round's result against these words: yes stops.")]
    public string? Words { get; set; }

    /// <summary>The assistant that judges the words.</summary>
    [Property("Judge", Description = "The saved assistant that judges the condition in words.")]
    public AssistantRef Judge { get; set; }

    /// <summary>The most rounds.</summary>
    [Property("Max rounds", Min = 1, Max = RoundsLimit, Description = "The most rounds in a final run; a draft runs one.")]
    public int MaxRounds { get; set; } = 3;

    /// <summary>The most model tokens the rounds and the judge may use before it stops.</summary>
    [Property("Token budget", Min = 1, Group = PropertyGroup.Advanced, Placeholder = "No budget",
        Description = "It runs no further round once this many tokens are used. Empty: no budget.")]
    public int? TokenBudget { get; set; }

    /// <summary>Which round's result it returns.</summary>
    [Property("Return", Description = "The last round's result, or the best one's by \"Best by\".")]
    public RepeatReturn Return { get; set; } = RepeatReturn.Last;

    /// <summary>The score of a round, highest best.</summary>
    [Property("Best by", Placeholder = "e.g. len(result)", Description = "An expression giving each round a number: the highest wins. It reads result, round and tokens.")]
    public string? BestBy { get; set; }

    /// <summary>The user's corrections of the judge's verdicts, made in the Decisions tab (DEC-093).</summary>
    [Property("Corrections", Group = PropertyGroup.Advanced, Description = "Your corrections of the judge's verdicts, made in the Decisions tab. Each applies while the round's result is unchanged.")]
    public IReadOnlyList<Override> Overrides { get; set; } = [];

    /// <inheritdoc />
    Port IFrameWidget.ItemOutput => Item;

    /// <inheritdoc />
    Port IFrameWidget.ResultInput => Result;

    /// <inheritdoc />
    bool IFrameWidget.ContinueWhenItemFails => false;

    /// <inheritdoc />
    int IRepeatFrameWidget.MaxRounds => _maxRounds;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StopWhen == StopCondition.Expression && string.IsNullOrWhiteSpace(Condition))
        {
            yield return ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "\"Condition\" is required when it stops on an expression.", "Write an expression, such as len(result) < 2000.").AtPath("condition");
        }

        if (StopWhen == StopCondition.Words && string.IsNullOrWhiteSpace(Words))
        {
            yield return ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "\"Condition in words\" is required when a model judges.", "Write what a good result is, such as \"every claim cites a contract\".").AtPath("words");
        }

        if (StopWhen == StopCondition.Words && Judge.IsEmpty)
        {
            yield return ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "\"Judge\" is required when a model judges.", "Pick a saved assistant to judge the rounds.").AtPath("judge");
        }

        if (Words is { Length: > RepeatJudge.MaxWordsLength })
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"Keep the condition to {RepeatJudge.MaxWordsLength} characters.", "Shorten it.").AtPath("words");
        }

        if (MaxRounds is < 1 or > RoundsLimit)
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"Max rounds is from 1 to {RoundsLimit}.", $"Set a number from 1 to {RoundsLimit}.").AtPath("maxRounds");
        }

        if (Return == RepeatReturn.Best && string.IsNullOrWhiteSpace(BestBy))
        {
            yield return ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "\"Best by\" is required to return the best round.", "Write an expression that scores a round, such as len(result).").AtPath("bestBy");
        }

        foreach (var (text, path) in new[] { (StopWhen == StopCondition.Expression ? Condition : null, "condition"), (Return == RepeatReturn.Best ? BestBy : null, "bestBy") })
        {
            if (!string.IsNullOrWhiteSpace(text) && Parse(text) is { Problem: { } problem })
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidExpression, problem, "Correct the expression. It can read result, previous, round and tokens.").AtPath(path);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>One item, the first round's: Input, or empty text. A draft or plan preview runs one round (DEC-089).</remarks>
    public IReadOnlyList<object> GetItems(IWidgetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _rounds.Clear();
        _judge.Reset();
        _maxRounds = new QualityProfile<int>(1, Math.Clamp(MaxRounds, 1, RoundsLimit)).For(context.Run.Mode);
        return [context.Get(Input) ?? string.Empty];
    }

    /// <inheritdoc />
    public async Task<RoundDecision> AfterRoundAsync(IWidgetContext context, IReadOnlyList<FrameItemResult> rounds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rounds);
        var last = rounds[^1];
        var number = last.Index + 1;
        var result = last.Value as string ?? string.Empty;
        var previous = _rounds.Count > 0 ? _rounds[^1].Result : null;
        var tokens = rounds.Sum(round => round.Usage?.TotalTokens ?? 0) + _judge.Tokens;
        var round = new Round(number, result) { Tokens = last.Usage?.TotalTokens };
        _rounds.Add(round);
        if (Return == RepeatReturn.Best && !string.IsNullOrWhiteSpace(BestBy))
        {
            round.Score = Score(BestBy, result, previous, number, tokens);
        }

        if (previous is not null && string.Equals(result, previous, StringComparison.Ordinal))
        {
            round.Reason = $"Nothing changed since round {number - 1}.";
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"■ Stopped after round {number} of {_maxRounds}: nothing changed since round {number - 1}."));
            return RoundDecision.Done;
        }

        if (StopWhen == StopCondition.Words)
        {
            var verdict = await _judge.JudgeAsync(context, Judge, Words!, number, result, Overrides, cancellationToken);
            (round.Met, round.Reason, round.Rejected) = (verdict.Met, verdict.Reason, verdict.Rejected);
            tokens += verdict.Tokens;
        }
        else
        {
            round.Met = Evaluate(Condition!, result, previous, number, tokens) is true;
            round.Reason = round.Met == true ? "The condition is true." : "The condition is false.";
        }

        if (round.Met == true || round.Rejected)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, round.Rejected
                ? $"■ Stopped after round {number} of {_maxRounds}: you rejected the judge's verdict."
                : $"✓ Round {number} of {_maxRounds} met the condition: {round.Reason}"));
            return RoundDecision.Done;
        }

        if (TokenBudget is { } budget && tokens >= budget)
        {
            round.BudgetSpent = true;
            context.RaiseTrace(TraceEntry.Create(TraceKind.Warning, $"■ Stopped after round {number} of {_maxRounds}: the token budget of {budget:N0} is spent ({tokens:N0} used)."));
            return RoundDecision.Done;
        }

        if (number < _maxRounds)
        {
            context.RaiseTrace(TraceEntry.Create(TraceKind.Decision, $"↺ Round {number + 1} of {_maxRounds}: {round.Reason}"));
        }

        return new RoundDecision(false, result);
    }

    /// <inheritdoc />
    public void Collect(IReadOnlyList<FrameItemResult> results) => ArgumentNullException.ThrowIfNull(results);

    /// <inheritdoc />
    /// <remarks>
    /// Keeps each round's result (<c>renders/rounds--result--round-N</c>), the judge's frozen verdicts and the round's
    /// decisions (<c>inferences/rounds--decisions</c>), reports corrections that no longer apply (FCH6006), rejected
    /// verdicts (FCH6007, the step stops) and rounds or budget used up without the condition met (FCH6008).
    /// </remarks>
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        foreach (var round in _rounds)
        {
            var draft = ArtifactDraft.Text(ArtifactFolder.Renders, Subject, "result", round.Result, "text/markdown") with { Qualifier = $"round-{round.Number}" };
            await context.Artifacts.PutAsync(draft, cancellationToken);
        }

        await _judge.KeepAsync(context, cancellationToken);
        if (Corrections.Trace(_judge.Applied) is { } trace)
        {
            context.RaiseTrace(trace);
        }

        var stale = _judge.Stale.Concat(Corrections.Unmatched(Overrides, _judge.Decisions)).Distinct().ToList();
        if (stale.Count > 0)
        {
            context.ReportIssue(ValidationIssue.Warning(
                IssueCodes.StaleCorrection,
                $"{stale.Count} correction{(stale.Count == 1 ? string.Empty : "s")} of yours no longer appl{(stale.Count == 1 ? "ies" : "y")}, because the round's result changed ({string.Join(", ", stale.Take(5).Select(correction => correction.Subject))}).",
                "Open the Decisions tab to re-attach or drop it. It isn't applied until you do."));
        }

        if (_rounds.FirstOrDefault(round => round.Rejected) is { } rejected)
        {
            var message = $"You rejected the judge's verdict on round {rejected.Number}, and its result hasn't changed since.";
            const string recommendation = "Change what the frame does so the result changes, or drop the rejection in the Decisions tab.";
            context.ReportIssue(ValidationIssue.Error(IssueCodes.RejectedGuess, message, recommendation));
            throw new WidgetException(message, recommendation) { Code = IssueCodes.RejectedGuess };
        }

        var last = _rounds.LastOrDefault();
        if (last is { Met: false } && (last.BudgetSpent || last.Number >= _maxRounds))
        {
            context.ReportIssue(ValidationIssue.Warning(
                IssueCodes.RoundsUsedUp,
                last.BudgetSpent
                    ? $"The token budget was spent after round {last.Number} before the condition was met; it returns round {Chosen()?.Number}."
                    : $"{_maxRounds} round{(_maxRounds == 1 ? " was" : "s were")} used up before the condition was met; it returns round {Chosen()?.Number}.",
                context.Run.Mode == RunMode.Final ? "Raise Max rounds or the budget, or loosen the condition." : "A draft runs one round: render the final to run them all."));
        }

        context.Set(Final, Chosen()?.Result ?? string.Empty);
        context.Set(Rounds, new Table(
            "Rounds",
            [
                new TableColumn("round", ColumnType.Number), new TableColumn("met", ColumnType.YesNo), new TableColumn("reason", ColumnType.Text),
                new TableColumn("score", ColumnType.Number), new TableColumn("tokens", ColumnType.Number), new TableColumn("result", ColumnType.Text),
            ],
            [.. _rounds.Select(round => (IReadOnlyList<object?>)[(decimal)round.Number, round.Met, round.Reason, round.Score, round.Tokens is { } t ? (decimal)t : null, round.Result])]));
    }

    // The round it returns: the best by score (the earliest of equals), else the last.
    private Round? Chosen() =>
        Return == RepeatReturn.Best && _rounds.Any(round => round.Score is not null)
            ? _rounds.Where(round => round.Score is not null).OrderByDescending(round => round.Score).ThenBy(round => round.Number).First()
            : _rounds.LastOrDefault();

    private static (Expression? Expression, string? Problem) Parse(string text)
    {
        try
        {
            return (Expression.Parse(text, ExpressionOptions.Columns), null);
        }
        catch (ExpressionException exception)
        {
            return (null, exception.Message);
        }
    }

    private static object? Value(string text, string result, string? previous, int round, long tokens)
    {
        var (expression, problem) = Parse(text);
        try
        {
            return expression?.Evaluate(new RoundScope(result, previous, round, tokens))
                ?? throw new WidgetException($"The expression \"{Short(text)}\" can't be read: {problem}", "Correct the expression.");
        }
        catch (ExpressionException exception)
        {
            throw new WidgetException($"The expression \"{Short(text)}\" failed on round {round}: {exception.Message}", "Correct the expression. It can read result, previous, round and tokens.");
        }
    }

    private static bool Evaluate(string text, string result, string? previous, int round, long tokens) =>
        Value(text, result, previous, round, tokens) is bool yes
            ? yes
            : throw new WidgetException($"The condition \"{Short(text)}\" didn't give true or false.", "Write a comparison, such as len(result) < 2000.");

    private static decimal? Score(string text, string result, string? previous, int round, long tokens)
    {
        var value = Value(text, result, previous, round, tokens);
        return value is decimal or double or int or long or float
            ? Convert.ToDecimal(value, CultureInfo.InvariantCulture)
            : throw new WidgetException($"\"Best by\" gave no number on round {round}.", "Write an expression that gives a number, such as len(result).");
    }

    private static string Short(string text) => text.Length > 60 ? text[..60] + "…" : text;

    // What the condition and Best by read: result, previous and tokens as columns, round and index as loop values.
    private sealed class RoundScope(string result, string? previous, int round, long tokens) : IExpressionScope
    {
        public bool TryGetVariable(string name, out object? value)
        {
            value = null;
            return false;
        }

        public bool TryGetStep(string step, string field, out object? value)
        {
            value = null;
            return false;
        }

        public bool TryGetLoopValue(string name, out object? value)
        {
            value = name is "round" or "index" ? (decimal)round : name == "item" ? result : null;
            return value is not null;
        }

        public bool TryGetColumn(string? table, string column, out object? value)
        {
            (var found, value) = table is null ? column.ToLowerInvariant() switch
            {
                "result" => (true, (object?)result),
                "previous" => (true, previous),
                "tokens" => (true, (decimal)tokens),
                _ => (false, null),
            } : (false, null);
            return found;
        }
    }

    // One round as the Rounds table and the decisions see it.
    private sealed class Round(int number, string result)
    {
        public int Number { get; } = number;

        public string Result { get; } = result;

        public bool? Met { get; set; }

        public string? Reason { get; set; }

        public decimal? Score { get; set; }

        public long? Tokens { get; init; }

        public bool Rejected { get; set; }

        public bool BudgetSpent { get; set; }
    }
}

/// <summary>How Repeat Until checks whether to stop.</summary>
public enum StopCondition
{
    /// <summary>An expression: true stops.</summary>
    Expression,

    /// <summary>Plain words a model judges: yes stops.</summary>
    Words,
}

/// <summary>Which round's result Repeat Until returns.</summary>
public enum RepeatReturn
{
    /// <summary>The last round's.</summary>
    Last,

    /// <summary>The best round's by "Best by".</summary>
    Best,
}
