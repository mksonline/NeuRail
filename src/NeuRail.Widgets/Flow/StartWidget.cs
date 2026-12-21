using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Flow;

/// <summary>
/// Where a flow begins (R2.15): it declares run inputs, which the run panel asks for before a run, and sets each as a
/// run variable that widgets read as <c>$var:Name</c>. A line of Inputs gives the name, then the type, flags and default,
/// as in <c>margin</c> = <c>number, required = 0.10</c> (<see cref="RunInput"/>). It has no inputs, so it runs first
/// (DEC-074). Its Inputs output lists the values, one <c>name: value</c> line each, for a chain that starts here.
/// </summary>
[Widget(TypeId, "Start", "Flow", Icon = "PlayCircle", Keywords = "begin, run inputs, variables, parameters, form", VariablesProperty = nameof(Inputs),
    Description = "Asks for run inputs before a run and sets them as $var: variables.")]
public sealed class StartWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.start";

    /// <summary>The run inputs' values, one <c>name: value</c> line each.</summary>
    [Output("Inputs")]
    public Output<string> Values { get; } = new();

    /// <summary>The run inputs, by name: the type (text, number or yes/no), then <c>, required</c> and <c>= default</c> if wanted.</summary>
    [Property("Inputs", Editor = Editors.KeyValue,
        Description = "One run input per line: its name, then text, number or yes/no, then \", required\" and \"= default\" if wanted (e.g. number, required = 0.10).")]
    public Dictionary<string, string> Inputs { get; set; } = [];

    /// <summary>The inputs this widget declares, in order, for the run panel and the server's checks.</summary>
    /// <param name="problems">Receives each line that can't be read, with its property path.</param>
    /// <returns>The inputs that could be read.</returns>
    public IReadOnlyList<RunInput> Declared(List<ValidationIssue>? problems = null)
    {
        var declared = new List<RunInput>();
        foreach (var (name, spec) in Inputs)
        {
            if (RunInput.TryParse(name, spec, out var input, out var problem))
            {
                declared.Add(input!);
            }
            else
            {
                problems?.Add(ValidationIssue.Error(IssueCodes.InvalidPropertyValue, problem!, "Write it like number, required = 0.10.").AtPath($"inputs.{name}"));
            }
        }

        return declared;
    }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        var problems = new List<ValidationIssue>();
        Declared(problems);
        return problems;
    }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var given = (context.Services.GetService(typeof(IRunInputs)) as IRunInputs)?.Values ?? new Dictionary<string, string>();
        var lines = new List<string>();
        foreach (var input in Declared())
        {
            var value = given.TryGetValue(input.Name, out var text) && text.Length > 0 ? text : input.Default;
            if (value is null)
            {
                if (input.Required)
                {
                    throw new WidgetException($"The run input {input.Name} has no value.", "Fill it in when the run panel asks, or give it a default.");
                }

                continue;
            }

            if (input.Check(value) is { } wrong)
            {
                throw new WidgetException($"The run input {input.Name} {wrong}", $"Give {input.Name} a {VariableTypes.Label(input.Type).ToLowerInvariant()} value.");
            }

            context.SetVariable(input.Name, value);
            lines.Add($"{input.Name}: {value}");
        }

        context.Set(Values, string.Join('\n', lines));
        return Task.CompletedTask;
    }
}
