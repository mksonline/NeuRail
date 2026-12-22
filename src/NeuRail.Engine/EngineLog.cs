using NeuRail.Core.Runs;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>Source-generated log messages for runs. They log ids, counts and timings, never values.</summary>
internal static partial class EngineLog
{
    /// <summary>Logs the start of a run.</summary>
    /// <param name="logger">The engine's logger.</param>
    /// <param name="runId">The run id.</param>
    /// <param name="workflowId">The workflow id.</param>
    /// <param name="widgetCount">How many widgets the workflow has.</param>
    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Run {RunId} of workflow {WorkflowId} started with {WidgetCount} widgets")]
    public static partial void RunStarted(ILogger logger, string runId, string workflowId, int widgetCount);

    /// <summary>Logs the end of a run.</summary>
    /// <param name="logger">The engine's logger.</param>
    /// <param name="runId">The run id.</param>
    /// <param name="status">How the run ended.</param>
    /// <param name="elapsedMilliseconds">How long it took.</param>
    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Run {RunId} ended: {Status} after {ElapsedMilliseconds} ms")]
    public static partial void RunCompleted(ILogger logger, string runId, RunStatus status, long elapsedMilliseconds);

    /// <summary>Logs a widget that ran out of time.</summary>
    /// <param name="logger">The engine's logger.</param>
    /// <param name="runId">The run id.</param>
    /// <param name="widgetType">The widget type id.</param>
    /// <param name="widgetId">The widget instance id.</param>
    /// <param name="timeoutSeconds">The timeout it exceeded.</param>
    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Run {RunId}: widget {WidgetType} ({WidgetId}) timed out after {TimeoutSeconds} s")]
    public static partial void WidgetTimedOut(ILogger logger, string runId, string widgetType, string widgetId, int timeoutSeconds);

    /// <summary>Logs a step that couldn't start because a reference couldn't be filled in; never a name or a value.</summary>
    /// <param name="logger">The engine's logger.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="widgetType">The widget's type id.</param>
    /// <param name="widgetId">The widget's id.</param>
    /// <param name="code">The issue code, such as FCH5006.</param>
    [LoggerMessage(EventId = 2004, Level = LogLevel.Warning, Message = "Run {RunId}: widget {WidgetType} ({WidgetId}) didn't start: {Code}")]
    public static partial void ReferencesRefused(ILogger logger, string runId, string widgetType, string widgetId, string code);

    /// <summary>Logs a frame owner that failed unexpectedly while giving its items (DEC-074).</summary>
    /// <param name="logger">The engine's logger.</param>
    /// <param name="exception">What went wrong.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="widgetType">The widget's type id.</param>
    /// <param name="widgetId">The widget's id.</param>
    /// <param name="reference">The reference shown to the user.</param>
    [LoggerMessage(EventId = 2005, Level = LogLevel.Error, Message = "Run {RunId}: widget {WidgetType} ({WidgetId}) failed to give its items (reference {Reference})")]
    public static partial void ItemsFailed(ILogger logger, Exception exception, string runId, string widgetType, string widgetId, string reference);

    /// <summary>A step's artifact uses couldn't be recorded (DEC-092); the step's result stands.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="widgetId">The widget's id.</param>
    /// <param name="exception">What went wrong.</param>
    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning, Message = "Run {RunId}: the artifacts widget {WidgetId} used couldn't be recorded")]
    public static partial void ArtifactUsesNotRecorded(ILogger logger, string runId, string widgetId, Exception exception);

    /// <summary>A widget asked for a service that isn't a widget service (DEC-106); logged once per type and run.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="runId">The run's id.</param>
    /// <param name="serviceType">The type the widget asked for.</param>
    [LoggerMessage(EventId = 2007, Level = LogLevel.Warning, Message = "Run {RunId}: a widget asked for {ServiceType}, which isn't a widget service; it got nothing")]
    public static partial void ServiceRefused(ILogger logger, string runId, string serviceType);
}
