using NeuRail.Core.Validation;

namespace NeuRail.Core.Runs;

/// <summary>
/// A step produced an issue while the run went on: a rule-based recommendation after a step (FCH6001 and on), or a
/// warning such as a failed source that an input set to "continue" left out (FCH4008).
/// </summary>
/// <param name="WidgetId">The widget the issue is about.</param>
/// <param name="Issue">The issue, with its code, severity, message and recommendation.</param>
public sealed record IssueRaised(string WidgetId, ValidationIssue Issue) : RunEvent;
