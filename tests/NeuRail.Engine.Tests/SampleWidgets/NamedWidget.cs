using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes its named input values as <c>name=value</c> pairs.</summary>
[Widget("test.named", "Named", "Testing")]
public sealed class NamedWidget : WidgetBase
{
    /// <summary>Text from any number of links, named or not.</summary>
    [Input("Parts", Required = false, Multiple = true)]
    public Input<string> Parts { get; } = new();

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(string.Join(";", context.GetNamed(Parts).Select(pair => $"{pair.Key}={pair.Value}")));
        return Task.CompletedTask;
    }
}
