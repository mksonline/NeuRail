namespace Flowchemy.Web.Client.Api;

/// <summary>A widget whose type has a newer version.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="From">The version on the canvas.</param>
/// <param name="To">The version this server offers.</param>
public sealed record WidgetUpgradeDto(string WidgetId, int From, int To);
