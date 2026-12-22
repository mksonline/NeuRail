using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Inputs;

/// <summary>Provides a fixed piece of text typed by the user, such as the name in the Hello World workflow.</summary>
[Widget("flowchemy.text-input", "Text Input", "Inputs", Icon = "TextFields", Keywords = "string, fixed text, constant, note",
    Description = "A fixed piece of text typed by the user.")]
public sealed class TextInputWidget : WidgetBase
{
    /// <summary>The text, passed downstream.</summary>
    [Output("Text")]
    public Output<string> Text { get; } = new();

    /// <summary>The text to provide.</summary>
    [Property("Text", Editor = Editors.MultilineText, Required = true, Placeholder = "e.g. World")]
    public string Value { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, Value);
        return Task.CompletedTask;
    }
}
