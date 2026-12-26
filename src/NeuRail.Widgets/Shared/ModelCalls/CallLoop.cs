using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>
/// Lets a model work with what it was offered until it answers or a budget ends (R7.5, DEC-140): it is asked, its calls
/// run one after another, and the results go back. The Agent and the Lead Agent use it. Everything a model or a
/// document could talk it into is decided here, in code:
/// <list type="bullet">
/// <item>Only what was offered can run (R7.6); <see cref="ModelCall"/> checks the name and the inputs.</item>
/// <item>What may change something runs only after the person who started the run allowed exactly that call (R7.7).</item>
/// <item>Both budgets are checked before each call: every call the model asks for is a step, whether it runs, fails or is
/// refused, and the tokens it may still take are estimated before they are spent.</item>
/// </list>
/// Used once per conversation. Loops that work on one task, such as a lead and its helpers, share one
/// <see cref="CallBudget"/>.
/// </summary>
internal sealed class CallLoop
{
    /// <summary>The most characters of one result the model gets; the whole conversation is sent again with every step.</summary>
    public const int MaxResultCharacters = 16_000;

    /// <summary>Characters per token, a common rule of thumb for English text, for servers that report no tokens.</summary>
    private const int CharactersPerToken = OntologyContextPackBuilder.CharactersPerToken;

    private const int MaxFoundCharacters = 2_000;

    /// <summary>
    /// What the terminal calls something that wasn't offered: the name is the model's own text, and the terminal shows a
    /// tool's name even when it masks the rest. The refusal, which is masked, holds what the model wrote.
    /// </summary>
    public const string NotOffered = "(not offered)";

    private readonly ModelSetup _setup;
    private readonly IReadOnlyList<IModelCallable> _offered;
    private readonly CallBudget _budget;
    private readonly bool _askBeforeEveryCall;
    private readonly IWidgetContext _context;
    private readonly string _who;
    private readonly string _sources;
    private readonly List<string> _found = [];
    private readonly int _stepsBefore;
    private readonly long _tokensBefore;
    private bool _toldUsedUp;
    private bool _nobodyAnswers;

    /// <summary>Prepares a loop.</summary>
    /// <param name="setup">The model and its options.</param>
    /// <param name="offered">What the model may call; empty for a model that only answers.</param>
    /// <param name="budget">What it may use, together with every other loop that got the same budget.</param>
    /// <param name="askBeforeEveryCall">Whether the user is asked before calls that only read, too.</param>
    /// <param name="context">The step that runs it: it asks the user, and shows the calls.</param>
    /// <param name="who">What messages call it, at the start of a sentence.</param>
    /// <param name="sources">What messages call the things it was offered.</param>
    public CallLoop(ModelSetup setup, IReadOnlyList<IModelCallable> offered, CallBudget budget, bool askBeforeEveryCall, IWidgetContext context, string who = "The agent", string sources = "tools")
    {
        (_setup, _offered, _budget, _askBeforeEveryCall, _context, _who, _sources) = (setup, offered, budget, askBeforeEveryCall, context, who, sources);
        (_stepsBefore, _tokensBefore) = (budget.Steps, budget.Tokens);
    }

    /// <summary>Asks, and lets the model work until it answers or a budget ends.</summary>
    /// <param name="messages">The question, and what goes before it.</param>
    /// <param name="cancellationToken">Cancels the loop.</param>
    /// <returns>The answer, or what there is of one, and what it took.</returns>
    /// <exception cref="WidgetException">The model gave nothing to go on with, or its answer was cut off or declined.</exception>
    public async Task<CallLoopResult> RunAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        if (_offered.Count == 0)
        {
            var question = Estimate(_setup.Messages(messages));
            if (!Fits(question))
            {
                return End(CallLoopEnd.TokensUsedUp, string.Empty);
            }

            var reply = await CountedAsync(question, () => _setup.Chat.GetResponseAsync(_setup.Messages(messages), _setup.Options, cancellationToken));
            Spend(reply.Usage, question, Tokens(reply.Text.Length));
            return End(CallLoopEnd.Answered, reply.Text);
        }

        var conversation = new CallingConversation(_setup, messages, _offered);
        var offer = Tokens(_offered.Sum(each => each.Name.Length + each.Description.Length + each.Inputs.Sum(input => input.Name.Length + (input.Description?.Length ?? 0))));
        var said = string.Empty;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = Estimate(conversation.Messages) + offer;
            if (!Fits(next))
            {
                return End(CallLoopEnd.TokensUsedUp, said);
            }

            var before = conversation.Messages.Count;
            var mayCall = _budget.StepsLeft > 0;
            var turn = await CountedAsync(next, () => conversation.AskAsync(mayCall, cancellationToken), () => conversation.Unusable);
            Spend(turn.Usage, next, Estimate(conversation.Messages.Skip(before)));
            if (turn.Calls.Count == 0)
            {
                return End(mayCall ? CallLoopEnd.Answered : CallLoopEnd.StepsUsedUp, turn.Text);
            }

            said = string.IsNullOrWhiteSpace(turn.Text) ? said : turn.Text;

            // One after another, also when the model asks for several at once: each gets its own answer and its own step.
            var results = new List<ModelCallResult>();
            foreach (var call in turn.Calls)
            {
                results.Add(await StepAsync(call, cancellationToken));
            }

            conversation.Answer(results);
        }
    }

    private async Task<ModelCallResult> StepAsync(ModelCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var usedUp = _budget.StepsLeft == 0;
        if (usedUp && _toldUsedUp)
        {
            // One answer can ask for any number of calls: past the budget the terminal hears of the first.
            return ModelCallResult.Error(UsedUp());
        }

        var entry = new ToolCallEntry(_budget.NextId(), call.Target is null ? NotOffered : call.Name, ToolCallState.Started) { Inputs = call.Inputs };
        _context.ReportToolCall(entry);
        if (usedUp)
        {
            _toldUsedUp = true;
            return Refuse(UsedUp());
        }

        _budget.UseStep();
        if (call.Error is not null || call.Target is not { } target)
        {
            var error = await call.RunAsync(cancellationToken);
            _context.ReportToolCall(entry with { State = call.Target is null ? ToolCallState.Refused : ToolCallState.Failed, Result = error.Text });
            return error;
        }

        // A no holds for every loop on this budget, also for a helper that wouldn't have to ask (DEC-145). And a model that
        // insists doesn't get to ask the same thing until somebody gives in.
        var same = JsonSerializer.Serialize(new object[] { call.Name, call.Inputs.OrderBy(input => input.Key, StringComparer.Ordinal) });
        if (_budget.WasRefused(same))
        {
            return Refuse("The user already refused exactly this call. Don't ask for it again.");
        }

        if ((_askBeforeEveryCall || !target.OnlyReads) && await AskAsync(call, target, same, cancellationToken) is { } no)
        {
            return Refuse(no);
        }

        // Nothing stands between the answer and the call: the inputs are the ones that were shown.
        var started = Stopwatch.GetTimestamp();
        var result = await call.RunAsync(cancellationToken);
        _context.ReportToolCall(entry with
        {
            State = result.Failed ? ToolCallState.Failed : ToolCallState.Succeeded,
            Result = result.Text,
            ElapsedMilliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
        });
        if (!result.Failed)
        {
            _found.Add($"{call.Name}: {Cut(result.Text, MaxFoundCharacters)}");
        }

        if (result.Text.Length <= MaxResultCharacters)
        {
            return result;
        }

        var kept = Number(MaxResultCharacters);
        WidgetTrace(TraceKind.Warning, $"{call.Name} gave {Number(result.Text.Length)} characters; the model got the first {kept}.");
        return result with { Text = Cut(result.Text, MaxResultCharacters) + $"\n[Cut: this is the first {kept} of {Number(result.Text.Length)} characters.]" };

        string UsedUp() => $"The budget of {Steps(_budget.TightestInSteps.MaxSteps)} is used up, so this call was not made.";

        ModelCallResult Refuse(string why)
        {
            _context.ReportToolCall(entry with { State = ToolCallState.Refused, Result = why });
            return ModelCallResult.Error(why);
        }
    }

    // Asks the person who started the run; null when they allow this one call, else what the model and the terminal are told.
    private async Task<string?> AskAsync(ModelCall call, IModelCallable target, string same, CancellationToken cancellationToken)
    {
        // Nobody waits again and again for somebody who isn't there.
        if (_nobodyAnswers)
        {
            return "This call needs the user's answer, and nobody answered before, so it was not made.";
        }

        var answer = await _context.RequestApprovalAsync(
            new ApprovalRequest(call.Name, call.Inputs) { Description = target.Description, OnlyReads = target.OnlyReads, MayUseNetwork = target.MayUseNetwork },
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        switch (answer)
        {
            case ApprovalAnswer.Allowed:
                return null;
            case ApprovalAnswer.Refused:
                _budget.Refuse(same);
                return "The user refused this call. Don't ask for it again; go on without it, or say what is missing.";
            case ApprovalAnswer.TimedOut:
                _nobodyAnswers = true;
                return "Nobody answered in time, which counts as no, so this call was not made.";
            case ApprovalAnswer.NotShowable:
                return "Its inputs hold something that is or looks like a secret, which can't be shown to the user, so this call was not made.";
            default:
                _nobodyAnswers = true;
                return "This call needs the user's yes, and this run has nobody to ask, so it was not made.";
        }
    }

    // Whether the next request still fits. Its input is estimated, so the budget stops it before it is spent; what the model
    // writes back can't be known, so the last answer may go over by its own length.
    private bool Fits(long next)
    {
        if (next < _budget.TokensLeft)
        {
            return true;
        }

        // Too large from the start is the widget's own setting; a budget somebody else used up is just used up.
        if (_budget.Tokens > 0 || next < _budget.MaxTokens)
        {
            return false;
        }

        throw new WidgetException(
            $"The question and its context are about {Number(next)} tokens, more than the {Number(_budget.MaxTokens)} the step may use, so the model wasn't asked.",
            "Raise Most tokens, or give it less context.");
    }

    /// <summary>
    /// What a provider's client marks a failure with when the model can't call tools (<see cref="Exception.Data"/>), so
    /// a widget that offered a tool of its own can ask again without it.
    /// </summary>
    public const string NoToolsMark = "ToolsUnsupported";

    /// <summary>Whether a failure says that the model can't call tools.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns><see langword="true"/> when it carries <see cref="NoToolsMark"/>.</returns>
    public static bool SaysNoTools(Exception exception) => exception.Data.Contains(NoToolsMark);

    // A request that fails, or whose answer can't be used, was sent all the same: it counts, so a lead can't have a helper
    // fail again and again outside the budget (DEC-145).
    private async Task<T> CountedAsync<T>(long sent, Func<Task<T>> request, Func<ChatResponse?>? unusable = null)
    {
        try
        {
            return await request();
        }
        catch (Exception exception)
        {
            // A client that refuses an answer itself, as Claude's does without tools, says on the exception what it took (DEC-137).
            var answer = unusable?.Invoke();
            Spend(answer?.Usage ?? exception.Data[nameof(UsageDetails)] as UsageDetails, sent, Tokens(answer?.Text.Length ?? 0));
            throw;
        }
    }

    // A server that reports no tokens, or none for one side, is counted by estimate.
    private void Spend(UsageDetails? usage, long input, long output)
    {
        var known = (Input: usage?.InputTokenCount is > 0, Output: usage?.OutputTokenCount is > 0);
        if (known is { Input: false, Output: false } && usage?.TotalTokenCount is { } total and > 0)
        {
            _budget.UseTokens(total);
            return;
        }

        _budget.UseTokens(
            (known.Input ? usage!.InputTokenCount!.Value : input) + (known.Output ? usage!.OutputTokenCount!.Value : output),
            estimated: known is not { Input: true, Output: true });
    }

    private CallLoopResult End(CallLoopEnd end, string text)
    {
        var (used, tokens) = (_budget.Steps - _stepsBefore, _budget.Tokens - _tokensBefore);
        var took = $"{Steps(used)} and {(_budget.Estimated ? "about " : string.Empty)}{Number(tokens)} tokens";
        WidgetTrace(TraceKind.Step, $"Used {took}.");
        var empty = string.IsNullOrWhiteSpace(text);
        if (end != CallLoopEnd.Answered)
        {
            var steps = end == CallLoopEnd.StepsUsedUp;
            var limit = steps ? _budget.TightestInSteps : _budget.TightestInTokens;
            _context.ReportIssue(ValidationIssue.Warning(
                IssueCodes.RoundsUsedUp,
                steps
                    ? $"{_who} used up {Whose(limit)} {Steps(limit.MaxSteps)}{(empty ? $" and gave no last answer, so this is what its {_sources} found." : ", so it answered from what it had found.")}"
                    : $"{_who} used up {Whose(limit)} {Number(limit.MaxTokens)} tokens ({took}) before it had an answer, so this is what it had.",
                $"Raise {(steps ? "Most steps" : "Most tokens")}{(limit == _budget ? string.Empty : " of the lead")}, or ask for less at once."));
        }

        if (empty && _found.Count == 0)
        {
            throw new WidgetException(
                end == CallLoopEnd.Answered ? "The model gave no answer." : $"{_who} used up its budget ({took}) and has nothing to show for it.",
                end == CallLoopEnd.Answered ? "Run it again. If it keeps happening, pick another model." : "Raise its budget, or ask for less at once.");
        }

        if (empty && end == CallLoopEnd.Answered)
        {
            WidgetTrace(TraceKind.Warning, $"The model gave no answer, so this is what its {_sources} found.");
        }

        var answer = (end, empty) switch
        {
            (_, true) => $"There is no answer. This is what the {_sources} found:\n\n" + string.Join("\n\n", _found),
            (CallLoopEnd.TokensUsedUp, _) => "This isn't finished: the token budget was used up. The model's last words were:\n\n" + text,
            _ => text,
        };
        return new CallLoopResult(answer, end, used, tokens);
    }

    private string Whose(CallBudget limit) => limit == _budget ? "its" : "the lead's";

    private void WidgetTrace(TraceKind kind, string message) => _context.RaiseTrace(TraceEntry.Create(kind, message));

    private static long Estimate(IEnumerable<ChatMessage> messages) => Tokens(messages.SelectMany(message => message.Contents).Sum(content => (long)(content switch
    {
        TextContent text => text.Text.Length,
        TextReasoningContent thinking => thinking.Text.Length,
        FunctionCallContent call => call.Name.Length + (call.Arguments?.Sum(argument => argument.Key.Length + (argument.Value?.ToString()?.Length ?? 0)) ?? 0),
        FunctionResultContent result => result.Result?.ToString()?.Length ?? 0,
        _ => 0,
    })));

    private static long Tokens(long characters) => (characters + CharactersPerToken - 1) / CharactersPerToken;

    // Never through the middle of a character that takes two.
    private static string Cut(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    private static string Steps(int steps) => steps == 1 ? "1 step" : $"{Number(steps)} steps";

    private static string Number(long number) => number.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>What a <see cref="CallLoop"/> came to.</summary>
/// <param name="Text">The answer, or what there is of one.</param>
/// <param name="End">How it ended.</param>
/// <param name="Steps">How many calls were asked for in it, those of loops inside it included.</param>
/// <param name="Tokens">How many tokens it took, those of loops inside it included.</param>
internal sealed record CallLoopResult(string Text, CallLoopEnd End, int Steps, long Tokens);

/// <summary>How a <see cref="CallLoop"/> ended.</summary>
internal enum CallLoopEnd
{
    /// <summary>The model answered.</summary>
    Answered,

    /// <summary>The steps were used up; it answered from what it had.</summary>
    StepsUsedUp,

    /// <summary>The tokens were used up; it stopped there.</summary>
    TokensUsedUp,
}
