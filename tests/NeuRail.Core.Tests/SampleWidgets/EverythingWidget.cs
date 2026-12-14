using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget with every kind of port and property, to exercise descriptors, binding and validation.</summary>
[Widget("test.everything", "Everything", "Testing", Version = 2)]
public sealed class EverythingWidget : WidgetBase
{
    [Input("Prompt", Description = "What to answer.")]
    public Input<string> Prompt { get; } = new();

    [Input("Context", Required = false, Multiple = true)]
    public Input<IReadOnlyList<Document>> Context { get; } = new();

    [Output("Response")]
    public Output<string> Response { get; } = new();

    [Property("Title", Placeholder = "e.g. Greeting", Description = "Shown above the result.")]
    public string? Title { get; set; }

    [Property("Count", Min = 1, Max = 10)]
    public int Count { get; set; } = 3;

    [Property("Temperature", Min = 0, Max = 2, Group = PropertyGroup.Advanced)]
    public double Temperature { get; set; } = 0.7;

    [Property("Enabled")]
    public bool Enabled { get; set; } = true;

    [Property("Tone")]
    public Tone Tone { get; set; } = Tone.VeryFormal;

    [Property("Connection", Required = true)]
    public CredentialRef Credential { get; set; } = new("Echo");

    [Property("Attachment")]
    public FileRef Attachment { get; set; }

    [Property("Variables")]
    public Dictionary<string, string> Variables { get; set; } = [];

    [Property("Limit")]
    public int? Limit { get; set; }

    public string NotAProperty { get; set; } = string.Empty;

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var documents = context.GetAll(Context).Sum(list => list.Count);
        context.Set(Response, $"{context.Get(Prompt)} x{Count} ({documents} documents)");
        context.Publish(Title ?? "untitled", "Title");
        return Task.CompletedTask;
    }
}
