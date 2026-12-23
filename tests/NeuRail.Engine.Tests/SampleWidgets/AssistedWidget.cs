using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Stands in for a widget that reads a saved assistant, credential or ontology when it runs, as LLM Chat does.</summary>
[Widget("test.assisted", "Assisted", "Testing")]
public sealed class AssistedWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Assistant")]
    public AssistantRef Assistant { get; set; }

    [Property("Connection")]
    public CredentialRef Credential { get; set; }

    [Property("Ontology", Editor = Editors.Ontology)]
    public string? Ontology { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, "ran");
        return Task.CompletedTask;
    }
}
