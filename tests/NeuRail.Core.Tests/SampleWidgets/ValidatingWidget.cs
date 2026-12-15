using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>Adds its own checks: a warning for an unfilled placeholder and an error for "fail".</summary>
[Widget("test.validating", "Validating", "Testing")]
public sealed class ValidatingWidget : WidgetBase
{
    [Property("Template")]
    public string Template { get; set; } = "Hello {name}";

    public override IEnumerable<ValidationIssue> Validate()
    {
        if (Template.Contains("{name}", StringComparison.Ordinal))
        {
            yield return ValidationIssue.Warning("FCH3006", "Placeholder {name} has no value.", "Add it, or remove it.").AtPath("template");
        }

        if (Template == "fail")
        {
            yield return ValidationIssue.Error("TEST001", "The template can't be \"fail\".", "Write a real template.").AtPath("template");
        }
    }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
