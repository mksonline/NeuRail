using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Always reports a warning about itself, without a property path, and needs a name (empty by default).</summary>
[Widget("test.picky", "Picky", "Testing")]
public sealed class PickyWidget : WidgetBase
{
    [Property("Name", Required = true)]
    public string Name { get; set; } = string.Empty;

    public override IEnumerable<ValidationIssue> Validate()
    {
        yield return ValidationIssue.Warning("TEST001", "Picky about everything.", "Relax.");
    }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
