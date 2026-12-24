using System.Globalization;
using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>
/// A helper in a lead's frame that the lead's model may call (R7.10, DEC-145). The model sees a name, what the helper is
/// for and one input, the task: nothing of its tools, model or context, and no way to change them.
/// </summary>
internal sealed class CallableHelper : IModelCallable
{
    /// <summary>The one input.</summary>
    public const string TaskInput = "task";

    private const int MaxNameLength = 48;
    private static readonly ToolInput[] TaskOnly = [new(TaskInput, "What to do or find out. The helper knows nothing else, so say everything it needs.")];

    private readonly FrameHelper _helper;
    private readonly IFrameHelpers _helpers;
    private readonly CallBudget _budget;

    private CallableHelper(string name, FrameHelper helper, IFrameHelpers helpers, CallBudget budget) => (Name, _helper, _helpers, _budget) = (name, helper, helpers, budget);

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public string Description => string.IsNullOrWhiteSpace(_helper.Purpose) ? $"A helper called {_helper.Label}." : _helper.Purpose.Trim();

    /// <inheritdoc />
    public IReadOnlyList<ToolInput> Inputs => TaskOnly;

    /// <inheritdoc />
    /// <remarks>Giving a task changes nothing: what a helper does is asked for by the helper itself, in its own name.</remarks>
    public bool OnlyReads => true;

    /// <inheritdoc />
    /// <remarks>Never shown, as nobody is asked about a task; its tools say it for themselves.</remarks>
    public bool MayUseNetwork => true;

    /// <summary>The helpers of a frame, each under a name of its own.</summary>
    /// <param name="helpers">The frame's helpers.</param>
    /// <param name="budget">What they and the lead may use together.</param>
    /// <returns>One per helper, in the frame's order.</returns>
    public static IReadOnlyList<CallableHelper> All(IFrameHelpers helpers, CallBudget budget)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<CallableHelper>();
        foreach (var helper in helpers.All)
        {
            var name = NameOf(helper.Label);
            name = name.Length == 0 ? $"helper_{all.Count + 1}" : name;
            var unique = name;
            for (var number = 2; !names.Add(unique); number++)
            {
                unique = string.Create(CultureInfo.InvariantCulture, $"{name}_{number}");
            }

            all.Add(new CallableHelper(unique, helper, helpers, budget));
        }

        return all;
    }

    /// <inheritdoc />
    public async Task<ModelCallResult> CallAsync(IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(inputs[TaskInput]))
        {
            return ModelCallResult.Error($"{Name} got no task.", "Say what it should do.");
        }

        // The task took the last step: without one of its own, a helper with tools could only guess.
        if (_helper.HasTools && _budget.StepsLeft == 0)
        {
            return ModelCallResult.Error($"No step is left for {Name} to look anything up, so it was not asked.", "Answer from what you have.");
        }

        var result = await _helpers.AskAsync(_helper.Id, inputs[TaskInput], _budget, cancellationToken);
        return result switch
        {
            { Problem: { } problem } => ModelCallResult.Error($"{Name} gave no answer: {problem}"),
            { Value: string text } when !string.IsNullOrWhiteSpace(text) => new ModelCallResult(text),
            _ => ModelCallResult.Error($"{Name} gave no answer."),
        };
    }

    // A label as a name every provider takes: "Order clerk" becomes order_clerk; empty when nothing of it is left.
    private static string NameOf(string label)
    {
        var name = new StringBuilder();
        foreach (var character in label.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                name.Append(char.ToLowerInvariant(character));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark && name.Length > 0 && name[^1] != '_')
            {
                name.Append('_');
            }

            if (name.Length == MaxNameLength)
            {
                break;
            }
        }

        return name.ToString().Trim('_');
    }
}
