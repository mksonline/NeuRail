using System.Text.Json.Serialization;
using NeuRail.Core.References;
using NeuRail.Core.Security;

namespace NeuRail.Core.Variables;

/// <summary>
/// A variable the workflows of one project share (R9.8, DEC-161), kept in the project's Configuration and exported with
/// it. A widget reads it as <c>$var:Name</c>, unless the run or the workflow sets one of that name.
/// </summary>
/// <param name="Name">The name.</param>
/// <param name="Value">The value; never a secret, since the project's file holds it.</param>
public sealed record ProjectVariable(string Name, string Value)
{
    /// <summary>The most variables of one project.</summary>
    public const int MaxPerProject = 100;

    /// <summary>The most characters all values of one project may have together.</summary>
    public const int MaxTotalLength = 1_000_000;

    /// <summary>The type of the value.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public VariableType Type { get; init; }

    /// <summary>What is wrong with the variable, or <see langword="null"/>.</summary>
    /// <returns>A sentence for the user; never the value.</returns>
    public string? Problem() =>
        !ReferenceNames.IsValid(Name) ? $"\"{Name}\" can't be a variable's name. {ReferenceNames.Rule}"
        : Value is null ? $"{Name} has no value."
        : !Enum.IsDefined(Type) ? $"{Name} has no type NeuRail knows."
        : HoldsSecret() ? $"The value of {Name} looks like a secret. A project's file holds its variables, so keep it under API Keys and use $api:{Name}."
        : Value.Length > 0 && VariableTypes.Problem(Type, Value) is { } wrong ? $"The value of {Name} {wrong}"
        : null;

    /// <summary>Whether the value looks like a secret someone typed, by itself or under this name, such as <c>Password</c>.</summary>
    /// <returns><see langword="true"/> when it does.</returns>
    public bool HoldsSecret() => Value is not null && (SecretText.HoldsTypedSecret(Value) || SecretText.HoldsTypedSecret($"{Name}={Value}"));

    /// <summary>What is wrong with a project's variables together: too many, too long, or a name twice.</summary>
    /// <param name="variables">The variables.</param>
    /// <returns>A sentence for the user, or <see langword="null"/>.</returns>
    public static string? ProblemOf(IReadOnlyList<ProjectVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        if (variables.Count > MaxPerProject)
        {
            return $"A project holds at most {MaxPerProject} variables.";
        }

        if (variables.Sum(variable => (long)(variable.Value?.Length ?? 0)) > MaxTotalLength)
        {
            return $"The values of a project's variables have at most {MaxTotalLength:N0} characters together.";
        }

        return variables.GroupBy(variable => variable.Name, ReferenceNames.Comparer).FirstOrDefault(group => group.Count() > 1) is { } twice
            ? $"The project has two variables named {twice.Key}."
            : null;
    }
}
