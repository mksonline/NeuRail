using NeuRail.Core.References;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Services;

/// <summary>
/// One run input that is asked before a run (R2.15, DEC-074): a row of Variables, or a line of a widget's own list of
/// inputs: the name, then the type (<c>text</c>, <c>long text</c>, <c>number</c> or <c>yes/no</c>), optionally <c>, required</c>, and optionally <c>= default</c>, as in
/// <c>number, required = 0.10</c>. The run panel and the server read the same line with <see cref="TryParse"/>.
/// </summary>
/// <param name="Name">The input's name, which widgets read as <c>$var:Name</c>.</param>
/// <param name="Type">The type its value must have.</param>
/// <param name="Required">Whether a run needs a value for it (its default counts).</param>
/// <param name="Default">The value used when the run panel leaves it empty, or <see langword="null"/>.</param>
public sealed record RunInput(string Name, VariableType Type, bool Required, string? Default)
{
    /// <summary>The most run inputs one run may carry.</summary>
    public const int MaxInputs = 50;

    /// <summary>The longest value of a run input, unless its type is long text (<see cref="VariableTypes.MaxLengthOf"/>).</summary>
    public const int MaxValueLength = VariableTypes.MaxLength;

    /// <summary>The type words, as users write them.</summary>
    public static IReadOnlyDictionary<string, VariableType> TypeWords { get; } = new Dictionary<string, VariableType>(StringComparer.OrdinalIgnoreCase)
    {
        ["text"] = VariableType.Text,
        ["number"] = VariableType.Number,
        ["yes/no"] = VariableType.YesNo,
        ["long text"] = VariableType.LongText,
    };

    /// <summary>Reads a run input from its name and its line.</summary>
    /// <param name="name">The input's name.</param>
    /// <param name="spec">The type, flags and default, such as <c>number, required = 0.10</c>; empty means optional text.</param>
    /// <param name="input">The input when the line can be read.</param>
    /// <param name="problem">What is wrong when it can't, written for the user.</param>
    /// <returns>Whether the line could be read.</returns>
    public static bool TryParse(string name, string? spec, out RunInput? input, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(name);
        input = null;
        problem = null;
        name = name.Trim();
        if (!ReferenceNames.IsValid(name))
        {
            problem = $"\"{name}\" can't be a run input's name: widgets read it as $var:{name}. {ReferenceNames.Rule}";
            return false;
        }

        var text = (spec ?? string.Empty).Trim();
        string? fallback = null;
        var equals = text.IndexOf('=', StringComparison.Ordinal);
        if (equals >= 0)
        {
            fallback = text[(equals + 1)..].Trim();
            text = text[..equals].Trim();
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var type = VariableType.Text;
        if (parts.Length > 0 && !TypeWords.TryGetValue(parts[0], out type))
        {
            problem = $"The run input \"{name}\" has the type \"{parts[0]}\"; use text, number or yes/no.";
            return false;
        }

        var required = false;
        foreach (var flag in parts.Skip(1))
        {
            if (flag.Equals("required", StringComparison.OrdinalIgnoreCase))
            {
                required = true;
            }
            else if (!flag.Equals("optional", StringComparison.OrdinalIgnoreCase))
            {
                problem = $"The run input \"{name}\" says \"{flag}\"; write required or optional after the type.";
                return false;
            }
        }

        if (fallback is { Length: > 0 } && Check(type, fallback) is { } wrong)
        {
            problem = $"The default of the run input \"{name}\" {wrong}";
            return false;
        }

        input = new RunInput(name, type, required, fallback is { Length: > 0 } ? fallback : null);
        return true;
    }

    /// <summary>Checks a value against the input's type and length.</summary>
    /// <param name="value">The value given for the input.</param>
    /// <returns>What is wrong, as the end of a sentence about the value, or <see langword="null"/> when it fits.</returns>
    public string? Check(string value) => Check(Type, value);

    private static string? Check(VariableType type, string value) => VariableTypes.Problem(type, value);
}
