using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Flow;

/// <summary>
/// Marks a result of the flow (R2.15): it publishes the linked text under its name in the run's output panel. A flow
/// may have several, such as "Approved" and "Needs review" at the ends of an If / Else; the one on the branch not taken
/// is skipped.
/// </summary>
[Widget("flowchemy.end", "End", "Flow", Icon = "SportsScore", Keywords = "finish, result, stop",
    Description = "Marks a result of the flow and shows it under its name.")]
public sealed class EndWidget : WidgetBase
{
    /// <summary>The result.</summary>
    [Input("Result")]
    public Input<string> Result { get; } = new();

    /// <summary>The result's name, shown as its title.</summary>
    [Property("Name", Required = true, Placeholder = "e.g. Summary", Description = "The result's name in the output panel.")]
    public string Name { get; set; } = "Result";

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(context.Get(Result) ?? string.Empty, Name.Trim());
        return Task.CompletedTask;
    }
}
