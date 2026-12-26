using NeuRail.Core.Descriptors;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Logic;

/// <summary>
/// Sets a runtime variable for the rest of the run (R1.38): widgets after it read the value as <c>$var:Name</c>. The value
/// is an expression (R1.49), such as <c>round($var:Minutes * 60)</c> or <c>steps.Summary.response</c>; the linked text
/// passes through unchanged, so the widget can sit inside a chain.
/// </summary>
[Widget(TypeId, "Set Variable", WidgetCategories.Steer, Icon = "DataObject", Keywords = "assign, expression, var, value", VariablesProperty = nameof(Name),
    Description = "Sets a runtime variable to the value of an expression for the widgets after it.")]
public sealed class SetVariableWidget : WidgetBase
{
    /// <summary>The widget's type id, for the server's checks that know which variables a workflow sets.</summary>
    public const string TypeId = "flowchemy.set-variable";

    /// <summary>Text that passes through unchanged, to place the widget in a chain.</summary>
    [Input("Input", Required = false)]
    public Input<string> Input { get; } = new();

    /// <summary>The input, unchanged, or the value when nothing is linked.</summary>
    [Output("Output")]
    public Output<string> Output { get; } = new();

    /// <summary>The variable's name, without <c>$var:</c>.</summary>
    [Property("Variable", Required = true, Placeholder = "e.g. Answer", Description = "The name widgets after this one read as $var:Name.")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The value, as an expression; the engine evaluates it before the widget runs.</summary>
    [Property("Value", Editor = Editors.Expression, Required = true, Placeholder = "e.g. steps.Summary.response")]
    public string Value { get; set; } = string.Empty;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (!string.IsNullOrWhiteSpace(Name) && !ReferenceNames.IsValid(Name.Trim()))
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{Name}\" isn't a valid variable name.",
                    "Start with a letter or _, then use letters, digits or _ (at most 64), without $var:.")
                .AtPath("name");
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.SetVariable(Name.Trim(), Value);
        context.Set(Output, context.Get(Input) ?? Value);
        return Task.CompletedTask;
    }
}
