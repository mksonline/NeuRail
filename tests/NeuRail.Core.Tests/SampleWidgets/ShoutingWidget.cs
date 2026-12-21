using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>Changes a value when it is set, so it doesn't survive a JSON round trip.</summary>
[Widget("test.shouting", "Shouting", "Testing")]
public sealed class ShoutingWidget : WidgetBase
{
    private string _text = "hi";

    [Property("Text")]
    public string Text
    {
        get => _text;
        set => _text = value + "!";
    }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
