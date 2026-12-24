using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>
/// Something that happened during a workflow run. The engine streams run events to the browser, which shows each
/// widget's status and the results from them. A run starts with <see cref="RunStarted"/> and always ends with
/// <see cref="RunCompleted"/> (<c>docs/ARCHITECTURE.md</c> §6). In JSON, the <c>type</c> property names the event,
/// for example <c>"widgetStarted"</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RunStarted), "runStarted")]
[JsonDerivedType(typeof(WidgetStarted), "widgetStarted")]
[JsonDerivedType(typeof(WidgetSucceeded), "widgetSucceeded")]
[JsonDerivedType(typeof(WidgetFailed), "widgetFailed")]
[JsonDerivedType(typeof(WidgetSkipped), "widgetSkipped")]
[JsonDerivedType(typeof(IssueRaised), "issueRaised")]
[JsonDerivedType(typeof(ResultPublished), "resultPublished")]
[JsonDerivedType(typeof(IterationStarted), "iterationStarted")]
[JsonDerivedType(typeof(IterationCompleted), "iterationCompleted")]
[JsonDerivedType(typeof(TraceRaised), "traceRaised")]
[JsonDerivedType(typeof(RunPaused), "runPaused")]
[JsonDerivedType(typeof(RunResumed), "runResumed")]
[JsonDerivedType(typeof(ToolCallReported), "toolCallReported")]
[JsonDerivedType(typeof(ApprovalRequested), "approvalRequested")]
[JsonDerivedType(typeof(ApprovalAnswered), "approvalAnswered")]
[JsonDerivedType(typeof(RunCompleted), "runCompleted")]
public abstract record RunEvent;
