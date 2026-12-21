using System.Globalization;
using NeuRail.Core.References;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Services;

/// <summary>
/// One run input a Start widget asks for (R2.15, DEC-074), read from a line of its Inputs: the name, then the type
/// (<c>text</c>, <c>number</c> or <c>yes/no</c>), optionally <c>, required</c>, and optionally <c>= default</c>, as in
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

    /// <summary>The longest value of a run input, as for variables.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>The type words, as users write them.</summary>
    public static IReadOnlyDictionary<string, VariableType> TypeWords { get; } = new Dictionary<string, VariableType>(StringComparer.OrdinalIgnoreCase)
    {
        ["text"] = VariableType.Text,
        ["number"] = VariableType.Number,
        ["yes/no"] = VariableType.YesNo,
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

    private static string? Check(VariableType type, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > MaxValueLength)
        {
            return $"is longer than {MaxValueLength:N0} characters.";
        }

        if (ReferenceSyntax.FindAny(value) is { } reference)
        {
            return $"contains {reference.Prefix}, which a run input can't hold.";
        }

        return type switch
        {
            VariableType.Number when !double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number)
                => "must be a number, written with a dot, such as 0.10.",
            VariableType.YesNo when !bool.TryParse(value.Trim(), out _) => "must be true or false.",
            _ => null,
        };
    }
}
