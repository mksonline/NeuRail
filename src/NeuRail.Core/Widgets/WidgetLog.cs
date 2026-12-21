using Microsoft.Extensions.Logging;

namespace NeuRail.Core.Widgets;

/// <summary>Source-generated log messages for widget runs. They log ids and timings, never values.</summary>
internal static partial class WidgetLog
{
    private static readonly Func<ILogger, string, string, IDisposable?> WidgetScope =
        LoggerMessage.DefineScope<string, string>("Widget {WidgetType} {WidgetId}");

    /// <summary>Starts the logging scope of one widget run.</summary>
    /// <param name="logger">The run's logger.</param>
    /// <param name="widgetType">The widget type id.</param>
    /// <param name="widgetId">The widget instance id.</param>
    /// <returns>The scope to dispose when the widget finishes.</returns>
    public static IDisposable? BeginWidgetScope(ILogger logger, string widgetType, string widgetId) =>
        WidgetScope(logger, widgetType, widgetId);

    /// <summary>Logs that a widget finished.</summary>
    /// <param name="logger">The run's logger.</param>
    /// <param name="widgetType">The widget type id.</param>
    /// <param name="widgetId">The widget instance id.</param>
    /// <param name="elapsedMilliseconds">How long it ran.</param>
    [LoggerMessage(EventId = 1001, Level = LogLevel.Debug, Message = "Widget {WidgetType} ({WidgetId}) finished in {ElapsedMilliseconds} ms")]
    public static partial void Finished(ILogger logger, string widgetType, string widgetId, double elapsedMilliseconds);

    /// <summary>Logs an unexpected widget failure with the reference shown to the user.</summary>
    /// <param name="logger">The run's logger.</param>
    /// <param name="exception">The failure.</param>
    /// <param name="widgetType">The widget type id.</param>
    /// <param name="widgetId">The widget instance id.</param>
    /// <param name="reference">The reference shown to the user.</param>
    [LoggerMessage(EventId = 1002, Level = LogLevel.Error, Message = "Widget {WidgetType} ({WidgetId}) failed unexpectedly; reference {Reference}")]
    public static partial void FailedUnexpectedly(ILogger logger, Exception exception, string widgetType, string widgetId, string reference);

    /// <summary>Logs that disposing a widget after its run failed; the run's outcome stands.</summary>
    /// <param name="logger">The run's logger.</param>
    /// <param name="exception">The failure.</param>
    /// <param name="widgetType">The widget type id.</param>
    /// <param name="widgetId">The widget instance id.</param>
    [LoggerMessage(EventId = 1003, Level = LogLevel.Warning, Message = "Widget {WidgetType} ({WidgetId}) failed to clean up")]
    public static partial void CleanupFailed(ILogger logger, Exception exception, string widgetType, string widgetId);
}
