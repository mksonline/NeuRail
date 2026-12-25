using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Runs;

/// <summary>Run events cross the wire to the browser (M5), so their JSON shape is part of the contract.</summary>
public sealed class RunEventTests
{
    public static TheoryData<RunEvent, string> Events => new()
    {
        { new RunStarted("run-1", "main"), """{"type":"runStarted","runId":"run-1","workflowId":"main"}""" },
        { new WidgetStarted("llm"), """{"type":"widgetStarted","widgetId":"llm"}""" },
        {
            new WidgetSucceeded("llm", [new OutputPreview("response", "text", "ECHO: Hi")], 12),
            """{"type":"widgetSucceeded","widgetId":"llm","outputs":[{"portId":"response","dataType":"text","text":"ECHO: Hi"}],"elapsedMilliseconds":12,"inputs":[],"parameters":[],"fromCache":false}"""
        },
        {
            new WidgetSucceeded("deck", [new OutputPreview("deckFile", "file", "q3.pptx (2 KB)") { FileId = "a1" }], 3),
            """{"type":"widgetSucceeded","widgetId":"deck","outputs":[{"portId":"deckFile","dataType":"file","text":"q3.pptx (2 KB)","fileId":"a1"}],"elapsedMilliseconds":3,"inputs":[],"parameters":[],"fromCache":false}"""
        },
        {
            new WidgetSucceeded("llm", [], 0) { Inputs = [new InputPreview("prompt", "tone", "greeting", "prompt", "text", 2, "Hi")], FromCache = true },
            """{"type":"widgetSucceeded","widgetId":"llm","outputs":[],"elapsedMilliseconds":0,"inputs":[{"portId":"prompt","name":"tone","fromWidgetId":"greeting","fromPortId":"prompt","dataType":"text","size":2,"text":"Hi"}],"parameters":[],"fromCache":true}"""
        },
        { new WidgetSkipped("result", "It needs LLM Chat."), """{"type":"widgetSkipped","widgetId":"result","reason":"It needs LLM Chat."}""" },
        {
            new IssueRaised("llm", ValidationIssue.Info("FCH6003", "Repeats.", "Pick a model.")),
            """{"type":"issueRaised","widgetId":"llm","issue":{"code":"FCH6003","severity":"info","message":"Repeats.","recommendation":"Pick a model.","path":null,"line":null,"column":null}}"""
        },
        { new WidgetFailed("llm", "Nope.", null), """{"type":"widgetFailed","widgetId":"llm","message":"Nope.","recommendation":null}""" },
        {
            // DEC-091: the tokens a step used and why it ran; runs stored before them read back without (the cases above).
            new WidgetSucceeded("llm", [], 7) { Usage = new ModelUsage(380, 32), Why = new StepWhy(StepWhyKind.Changed) { Changed = ["property:prompt"] } },
            """{"type":"widgetSucceeded","widgetId":"llm","outputs":[],"elapsedMilliseconds":7,"inputs":[],"parameters":[],"fromCache":false,"usage":{"inputTokens":380,"outputTokens":32,"totalTokens":412},"why":{"kind":"changed","changed":["property:prompt"]}}"""
        },
        {
            new WidgetFailed("llm", "Nope.", null) { Usage = new ModelUsage(10, null), Why = new StepWhy(StepWhyKind.RunThisStep) },
            """{"type":"widgetFailed","widgetId":"llm","message":"Nope.","recommendation":null,"usage":{"inputTokens":10,"outputTokens":null,"totalTokens":10},"why":{"kind":"runThisStep","changed":[]}}"""
        },
        {
            // R4.15: a failure carries its code; runs stored before codes read back without (the cases above).
            new WidgetFailed("save", "The file is gone.", "Run the widget that made it.") { Code = "FCH6010" },
            """{"type":"widgetFailed","widgetId":"save","message":"The file is gone.","recommendation":"Run the widget that made it.","code":"FCH6010"}"""
        },
        {
            // R7.12: a failure about one property names it; without one the JSON is as before.
            new WidgetFailed("llm", "Nope.", null) { Code = "FCH5004", Property = "prompt" },
            """{"type":"widgetFailed","widgetId":"llm","message":"Nope.","recommendation":null,"code":"FCH5004","property":"prompt"}"""
        },
        {
            new ResultPublished("result", "Greeting", "text", "ECHO: Hi"),
            """{"type":"resultPublished","widgetId":"result","title":"Greeting","dataType":"text","value":"ECHO: Hi"}"""
        },
        { new RunPaused("chat", "before"), """{"type":"runPaused","widgetId":"chat","breakpoint":"before"}""" },
        { new RunPaused("m", "before-query") { Item = 2 }, """{"type":"runPaused","widgetId":"m","breakpoint":"before-query","item":2}""" },
        { new RunResumed("chat", ResumeKind.StepInto), """{"type":"runResumed","widgetId":"chat","how":"stepInto"}""" },
        { new RunResumed("chat", ResumeKind.TimedOut), """{"type":"runResumed","widgetId":"chat","how":"timedOut"}""" },
        {
            new ApprovalRequested("agent", "q1", "add_note", new Dictionary<string, string> { ["text"] = "Hi" }) { Description = "Adds a note", MayUseNetwork = true },
            """{"type":"approvalRequested","widgetId":"agent","id":"q1","name":"add_note","inputs":{"text":"Hi"},"description":"Adds a note","onlyReads":false,"mayUseNetwork":true}"""
        },
        { new ApprovalAnswered("agent", "q1", ApprovalAnswer.TimedOut), """{"type":"approvalAnswered","widgetId":"agent","id":"q1","answer":"timedOut"}""" },
        {
            new ToolCallReported("agent", new ToolCallEntry("1", "add_note", ToolCallState.Started) { Inputs = new Dictionary<string, string> { ["text"] = "Hi" } }),
            """{"type":"toolCallReported","widgetId":"agent","call":{"id":"1","tool":"add_note","state":"started","inputs":{"text":"Hi"}}}"""
        },
        {
            new ToolCallReported("agent", new ToolCallEntry("1", "add_note", ToolCallState.Succeeded) { Result = "ok", ElapsedMilliseconds = 5 }),
            """{"type":"toolCallReported","widgetId":"agent","call":{"id":"1","tool":"add_note","state":"succeeded","inputs":{},"result":"ok","elapsedMilliseconds":5}}"""
        },
        {
            new RunCompleted(RunStatus.Cancelled, [ValidationIssue.Warning("FCH3006", "No value.").AtPath("widgets[1].properties.template")], 40),
            """{"type":"runCompleted","status":"cancelled","issues":[{"code":"FCH3006","severity":"warning","message":"No value.","recommendation":null,"path":"widgets[1].properties.template","line":null,"column":null}],"elapsedMilliseconds":40}"""
        },
    };

    [Theory]
    [MemberData(nameof(Events))]
    public void Serialize_AsRunEvent_WritesTheTypeFirstAndCamelCase(RunEvent runEvent, string expected)
    {
        Assert.Equal(expected, JsonSerializer.Serialize(runEvent, JsonSerializerOptions.Web));
    }

    [Theory]
    [MemberData(nameof(Events))]
    public void Deserialize_AsRunEvent_RestoresTheEventType(RunEvent runEvent, string json)
    {
        var restored = JsonSerializer.Deserialize<RunEvent>(json, JsonSerializerOptions.Web);

        Assert.IsType(runEvent.GetType(), restored);
        Assert.Equal(json, JsonSerializer.Serialize(restored, JsonSerializerOptions.Web));
    }

    [Fact]
    public void Deserialize_WidgetFailedStoredBeforeCodes_HasNoCode()
    {
        var read = JsonSerializer.Deserialize<RunEvent>("""{"type":"widgetFailed","widgetId":"llm","message":"Nope.","recommendation":null}""", JsonSerializerOptions.Web);

        var failed = Assert.IsType<WidgetFailed>(read);
        Assert.Null(failed.Code);
        Assert.Null(failed.Property);
        Assert.Equal("Nope.", failed.Message);
    }

    [Fact]
    public void Deserialize_WidgetFailedWithACode_KeepsIt()
    {
        var read = JsonSerializer.Deserialize<RunEvent>("""{"type":"widgetFailed","widgetId":"llm","message":"Nope.","recommendation":null,"code":"FCH6013"}""", JsonSerializerOptions.Web);

        Assert.Equal(IssueCodes.WidgetTimedOut, Assert.IsType<WidgetFailed>(read).Code);
    }
}
