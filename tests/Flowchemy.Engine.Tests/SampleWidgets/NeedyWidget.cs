using Flowchemy.Core.Widgets;

namespace Flowchemy.Engine.Tests.SampleWidgets;

/// <summary>A widget that needs one component and would like another, for the requirement checks.</summary>
[Widget("test.needy", "Needy", "Testing")]
[Requires("gpu", Purpose = "Runs the model.")]
[Requires("ocr", Optional = true, Purpose = "Reads scans.")]
public sealed class NeedyWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, "ran");
        return Task.CompletedTask;
    }
}
