using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Inputs;

/// <summary>
/// The values a workflow starts from (R9.9, DEC-161), one row each (<see cref="VariableRow"/>): typed here, asked before a
/// run, or taken from the project or the workspace. Every widget reads them as <c>$var:Name</c>, whatever is closest: the
/// run, the workflow, the project, the workspace. Each is also an output, so it can be linked (R9.10). It has no inputs,
/// so it runs first (DEC-074).
/// </summary>
[Widget(TypeId, "Variables", WidgetCategories.Gather, Version = 2, Icon = "DataObject", VariablesProperty = nameof(Rows), VariableOutputs = true,
    Keywords = "start, run inputs, text input, fixed text, constant, note, parameters, form",
    Description = "Values the workflow starts from: typed here, asked before a run, or shared by the project or the workspace.")]
public sealed class VariablesWidget : WidgetBase
{
    /// <summary>The widget's type id; it was Start until version 2.</summary>
    public const string TypeId = "flowchemy.start";

    /// <summary>All values, one <c>name: value</c> line each.</summary>
    [Output("All values", Description = "Every variable, one \"name: value\" line each.")]
    public Output<string> Values { get; } = new();

    /// <summary>The variables, in order: a row can use the ones above it.</summary>
    [Property("Variables", Description = "Every widget reads a variable as $var:Name. A value can use $var:Name too, for example a default from the project.")]
    public IReadOnlyList<VariableRow> Rows { get; set; } = [];

    private static readonly Lazy<WidgetDescriptor> Described = new(() => WidgetDescriptor.Create<VariablesWidget>());

    /// <summary>The id of the output that carries a variable.</summary>
    /// <param name="name">The variable's name.</param>
    /// <returns>The id, or <see langword="null"/> for a name that isn't valid.</returns>
    internal static string? OutputIdOf(string name) => Described.Value.OutputIdOf(name);

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate() => VariableRules.Check(Rows.Select((row, i) => (i, row)), Described.Value);

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var given = (context.Services.GetService(typeof(IRunInputs)) as IRunInputs)?.Values ?? new Dictionary<string, string>();
        var scopes = context.Services.GetService(typeof(IVariableScopes)) as IVariableScopes;
        var lines = new List<string>();
        foreach (var row in Rows)
        {
            if (await ValueOfAsync(row, given, scopes, cancellationToken).ConfigureAwait(false) is not { } value)
            {
                continue;
            }

            // A shared variable was checked where it is kept; here only its length counts.
            var type = row.From is VariableSource.Project or VariableSource.Workspace ? VariableType.LongText : row.Type;
            if (VariableTypes.Problem(type, value) is { } wrong)
            {
                throw new WidgetException($"The value of {row.Name} {wrong}", $"Give {row.Name} a {VariableTypes.Label(type).ToLowerInvariant()} value.");
            }

            context.SetVariable(row.Name, value, type);
            context.SetVariableOutput(row.Name, value);
            lines.Add($"{row.Name}: {value}");
        }

        context.Set(Values, string.Join('\n', lines));
    }

    // The row's value; null for one asked before a run that nobody gave and that isn't required.
    private static async ValueTask<string?> ValueOfAsync(
        VariableRow row, IReadOnlyDictionary<string, string> given, IVariableScopes? scopes, CancellationToken cancellationToken)
    {
        if (row.From is VariableSource.Project or VariableSource.Workspace)
        {
            var place = row.From == VariableSource.Project ? "project" : "workspace";
            return (scopes is null ? null : await scopes.FindAsync(row.From, row.Name, cancellationToken).ConfigureAwait(false))
                ?? throw new WidgetException(
                    $"The {place} has no variable named {row.Name}.",
                    row.From == VariableSource.Project ? "Add it in the project's Configuration." : "Add it on the Variables page.");
        }

        if (row.From == VariableSource.Run && given.TryGetValue(row.Name, out var answer) && answer.Length > 0)
        {
            return answer;
        }

        if (string.IsNullOrEmpty(row.Value))
        {
            return row.From == VariableSource.Run && !row.Required
                ? null
                : throw new WidgetException(
                    $"{row.Name} has no value.",
                    row.From == VariableSource.Run ? "Fill it in when the run asks for it, or give it a default." : "Type a value in Variables.");
        }

        return scopes is null ? row.Value : await scopes.FillAsync(row.Value, cancellationToken).ConfigureAwait(false);
    }
}
