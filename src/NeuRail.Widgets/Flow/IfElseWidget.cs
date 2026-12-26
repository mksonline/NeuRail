using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Flow;

/// <summary>
/// Sends the run down one of two exits by a condition (R2.16): Yes when the condition is true, No when it's false. The
/// condition is an expression (R1.49), such as <c>$var:margin &lt; 0.10</c>, evaluated by the engine before the widget
/// runs. Both exits are branch outputs (DEC-074): the one not chosen stays empty, so the widgets after it are skipped as
/// not taken instead of failing the run. The linked text goes out on the chosen exit; with nothing linked, the exit
/// carries <c>yes</c> or <c>no</c>.
/// </summary>
[Widget(TypeId, "If / Else", WidgetCategories.Steer, Icon = "CallSplit", Keywords = "condition, branch, decision, switch",
    Description = "Sends the run down Yes or No by a condition; the other exit is not taken.")]
public sealed class IfElseWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.if-else";

    /// <summary>The text to pass on down the chosen exit.</summary>
    [Input("Input", Required = false)]
    public Input<string> Input { get; } = new();

    /// <summary>The input, when the condition is true; empty (not taken) otherwise.</summary>
    [Output("Yes", Branch = true, Description = "Taken when the condition is true.")]
    public Output<string> Yes { get; } = new();

    /// <summary>The input, when the condition is false; empty (not taken) otherwise.</summary>
    [Output("No", Branch = true, Description = "Taken when the condition is false.")]
    public Output<string> No { get; } = new();

    /// <summary>The condition, as an expression that gives true or false.</summary>
    [Property("Condition", Editor = Editors.Expression, Required = true, Placeholder = "e.g. $var:margin < 0.10",
        Description = "An expression that gives true (Yes) or false (No).")]
    public string Condition { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var result = Condition.Trim();
        if (!bool.TryParse(result, out var yes))
        {
            var shown = result.Length > 40 ? string.Concat(result.AsSpan(0, 40), "…") : result;
            throw new WidgetException(
                $"The condition gave \"{shown}\", not true or false.",
                "Write a comparison, such as $var:margin < 0.10 or steps.Check.text == \"ok\".")
            {
                // A click on the failure opens the condition (R7.12, DEC-157).
                Property = "condition",
            };
        }

        context.Set(yes ? Yes : No, context.Get(Input) ?? (yes ? "yes" : "no"));
        return Task.CompletedTask;
    }
}
