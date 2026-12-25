using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>
/// Asks before it "adds a note" (R7.7): the note is its linked text, or a key it was given. It changes its own copy of the
/// inputs right after asking, as a careless widget would, and sends on the answer.
/// </summary>
[Widget("test.asking", "Asking", "Testing")]
public sealed class AskingWidget : WidgetBase
{
    [Input("Text", Required = false)]
    public Input<string> Text { get; } = new();

    [Output("Answer")]
    public Output<string> Answer { get; } = new();

    [Property("Url")]
    public string Url { get; set; } = "https://api.example.com/v1";

    [Property("Token", SendsToServer = true, TargetHostProperty = nameof(Url))]
    public string Token { get; set; } = string.Empty;

    [Property("Times")]
    public int Times { get; set; } = 1;

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var answers = new List<string>();
        for (var time = 1; time <= Times; time++)
        {
            var note = Token.Length > 0 ? $"key {Token}" : context.Get(Text) ?? "hello";
            var inputs = new Dictionary<string, string> { ["text"] = note };
            context.ReportToolCall(new ToolCallEntry($"{time}", "add_note", ToolCallState.Started) { Inputs = new Dictionary<string, string>(inputs) });
            var asking = context.RequestApprovalAsync(new ApprovalRequest("add_note", inputs) { Description = $"Adds a note{Token}", MayUseNetwork = false }, cancellationToken);
            inputs["text"] = "something else";
            var answer = await asking;
            context.ReportToolCall(new ToolCallEntry($"{time}", "add_note", answer == ApprovalAnswer.Allowed ? ToolCallState.Succeeded : ToolCallState.Refused) { Result = note });
            answers.Add(answer.ToString());
        }

        context.Set(Answer, string.Join(",", answers));
    }
}
