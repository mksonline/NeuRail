using System.Globalization;
using System.Text.Json;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Shared.ModelCalls;

/// <summary>
/// One call a model asked for, checked against what it was offered (R7.3): a known name, and exactly the declared inputs,
/// each a text, a number or true/false. A call that doesn't fit has an <see cref="Error"/> for the model and never runs.
/// </summary>
internal sealed class ModelCall
{
    /// <summary>The most characters the values of one call may have together.</summary>
    public const int MaxCharacters = 100_000;

    private ModelCall(string id, string name) => (Id, Name) = (id, name);

    /// <summary>The provider's id of the call, which its result carries.</summary>
    public string Id { get; }

    /// <summary>The name the model gave, shortened when it is no name we offered. Text from a model: show it, don't trust it.</summary>
    public string Name { get; }

    /// <summary>What it calls; <see langword="null"/> when nothing of that name was offered.</summary>
    public IModelCallable? Target { get; private init; }

    /// <summary>The checked values, by declared name; empty when the call doesn't fit.</summary>
    public IReadOnlyDictionary<string, string> Inputs { get; private init; } = new Dictionary<string, string>();

    /// <summary>Why the call doesn't fit, for the model; <see langword="null"/> when it may run.</summary>
    public ModelCallResult? Error { get; private init; }

    /// <summary>Runs the call when it fits, and gives the error back when it doesn't.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The result. A failure the user could fix is a result too, so the model can go on without it.</returns>
    public async Task<ModelCallResult> RunAsync(CancellationToken cancellationToken)
    {
        if (Error is not null || Target is null)
        {
            return Error ?? ModelCallResult.Error($"There is no \"{Name}\" here.");
        }

        try
        {
            return await Target.CallAsync(Inputs, cancellationToken);
        }
        catch (WidgetException exception)
        {
            return ModelCallResult.Error(exception.Message, exception.Recommendation);
        }
    }

    /// <summary>Checks a call.</summary>
    /// <param name="call">The call, as the model made it.</param>
    /// <param name="offered">What it was offered.</param>
    /// <returns>The call, with its target and values, or with an error.</returns>
    public static ModelCall Read(FunctionCallContent call, IReadOnlyList<IModelCallable> offered)
    {
        // Exactly the name we offered: a model that spells it another way is told the names.
        if (offered.FirstOrDefault(each => string.Equals(each.Name, call.Name, StringComparison.Ordinal)) is not { } target)
        {
            var name = Short(call.Name);
            return new ModelCall(call.CallId, name) { Error = ModelCallResult.Error($"There is no \"{name}\" here.", $"You can call: {string.Join(", ", offered.Select(each => each.Name))}.") };
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var problem = call.Exception is null ? Check(target, call.Arguments, values) : "The inputs aren't a JSON object.";
        return problem is null
            ? new ModelCall(call.CallId, target.Name)
            {
                // In the order the tool declares them, not the model's: it must not choose what the user reads last.
                Target = target,
                Inputs = target.Inputs.Where(input => values.ContainsKey(input.Name)).ToDictionary(input => input.Name, input => values[input.Name], StringComparer.Ordinal),
            }
            : new ModelCall(call.CallId, target.Name)
            {
                Target = target,
                Error = ModelCallResult.Error($"{target.Name} didn't run. {problem}", target.Inputs.Count == 0 ? "It takes no inputs." : $"It takes: {string.Join(", ", target.Inputs.Select(input => input.Name))}. Give each one as text."),
            };
    }

    private static string? Check(IModelCallable target, IDictionary<string, object?>? given, Dictionary<string, string> values)
    {
        var characters = 0L;
        foreach (var (name, value) in given ?? new Dictionary<string, object?>())
        {
            // Small models change a name's case; two spellings of one input are a mistake, not a choice for us to make.
            if (target.Inputs.FirstOrDefault(each => string.Equals(each.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } input)
            {
                return $"It has no input \"{Short(name)}\".";
            }

            if (values.ContainsKey(input.Name))
            {
                return $"\"{input.Name}\" is given twice.";
            }

            if (!TryText(value, out var text))
            {
                return $"\"{input.Name}\" must be text, not a list or an object.";
            }

            if (text is null)
            {
                continue;
            }

            characters += text.Length;
            if (characters > MaxCharacters)
            {
                return $"The inputs are longer than {MaxCharacters.ToString("N0", CultureInfo.InvariantCulture)} characters together.";
            }

            values.Add(input.Name, text);
        }

        var missing = target.Inputs.Where(input => !values.ContainsKey(input.Name) && !target.Optional.Contains(input.Name)).Select(input => input.Name).ToList();
        return missing.Count == 0 ? null : $"Missing: {string.Join(", ", missing)}.";
    }

    // Text, a number or true/false; null stands for "not given". Numbers keep the digits the model wrote.
    private static bool TryText(object? value, out string? text)
    {
        (var fits, text) = value switch
        {
            null => (true, null),
            string given => (true, given),
            bool given => (true, given ? "true" : "false"),
            JsonElement { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => (true, null),
            JsonElement { ValueKind: JsonValueKind.String } given => (true, given.GetString()),
            JsonElement { ValueKind: JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False } given => (true, given.GetRawText()),
            JsonElement => (false, null),
            IFormattable given and (int or long or double or decimal or float) => (true, given.ToString(null, CultureInfo.InvariantCulture)),
            _ => (false, null),
        };
        return fits;
    }

    // What a model wrote goes into a message, so it stays one short line.
    private static string Short(string? name)
    {
        var line = string.Concat((name ?? string.Empty).Where(character => !char.IsControl(character)));
        return line.Length <= 64 ? line : line[..64] + "…";
    }
}
