using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sends "ok", or fails with an expected error when <see cref="Fail"/> is set.</summary>
[Widget("test.flaky", "Flaky", "Testing")]
public sealed class FlakyWidget : WidgetBase
{
    /// <summary>The text it sends.</summary>
    [Output("Text")]
    public Output<string> Text { get; } = new();

    /// <summary>Whether it fails.</summary>
    [Property("Fail")]
    public bool Fail { get; set; }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new WidgetException("Flaky failed.", "Try again.");
        }

        context.Set(Text, "ok");
        return Task.CompletedTask;
    }
}
