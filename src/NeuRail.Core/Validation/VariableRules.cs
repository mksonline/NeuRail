using NeuRail.Core.Descriptors;
using NeuRail.Core.References;
using NeuRail.Core.Variables;

namespace NeuRail.Core.Validation;

/// <summary>The rules for the rows of Variables (R9.9), the same words in the browser and on the server.</summary>
public static class VariableRules
{
    /// <summary>Checks rows: each by itself, names used twice, and names too close to have an output each.</summary>
    /// <param name="rows">The rows with their places in the list.</param>
    /// <param name="descriptor">The widget type, which names the outputs.</param>
    /// <returns>The issues, each with the path <c>property.index</c>. Whether a shared variable exists is the caller's to check.</returns>
    public static IEnumerable<ValidationIssue> Check(IEnumerable<(int Index, VariableRow Row)> rows, WidgetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(descriptor);
        var names = new HashSet<string>(ReferenceNames.Comparer);
        var ports = new Dictionary<string, string>(StringComparer.Ordinal);
        // The list itself is reported as too long when it is read; the rows past the most aren't gone through one by one.
        foreach (var (index, row) in rows.Take(VariableRow.MaxRows))
        {
            var path = $"{descriptor.VariablesProperty}.{index}";
            if (row.Problem() is { } problem)
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, problem, "Correct the row in Variables.").AtPath(path);
            }
            else if (!names.Add(row.Name))
            {
                yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"Two rows are named {row.Name}.", "Rename one of them, or remove it.").AtPath(path);
            }
            else if (descriptor.OutputIdOf(row.Name) is { } port && !ports.TryAdd(port, row.Name))
            {
                yield return ValidationIssue.Warning(
                    IssueCodes.InvalidPropertyValue,
                    $"{row.Name} has no output of its own: its name is too close to {ports[port]}.",
                    $"Read it as $var:{row.Name}, or rename one of them.").AtPath(path);
            }
        }
    }
}
