namespace NeuRail.Core.Model;

/// <summary>
/// Whether a node shows its own result in the run's output panel, and under which name (R9.4, DEC-160). Every field is
/// optional, and a node without it follows the default: it shows its main output when nothing is linked to it
/// (<see cref="Descriptors.ShownResults"/> has the rule).
/// </summary>
public sealed record ResultSettings
{
    /// <summary>The longest name, in characters.</summary>
    public const int MaxNameLength = 200;

    /// <summary>The most outputs <see cref="Outputs"/> may name: those of a Variables with every row it can hold, and its own.</summary>
    public const int MaxOutputs = Variables.VariableRow.MaxRows + 1;

    /// <summary>On, off, or <see langword="null"/> to decide by itself.</summary>
    public bool? Show { get; init; }

    /// <summary>The name the result is shown under; the widget's own title or label when it is missing. It may use <c>$var:Name</c>.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// The outputs to show, by port id, each with its own name (empty for none), when it isn't the main output alone: an
    /// If / Else can show its Yes as "Approved" and its No as "Needs review". <see langword="null"/> for the main output.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Outputs { get; init; }

    /// <summary>Whether nothing is set, so the file can leave it out.</summary>
    /// <returns><see langword="true"/> when the node follows the default.</returns>
    public bool IsEmpty() => Show is null && string.IsNullOrWhiteSpace(Name) && Outputs is not { Count: > 0 };
}
