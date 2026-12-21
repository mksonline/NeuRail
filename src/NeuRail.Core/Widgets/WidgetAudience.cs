using System.Text.Json.Serialization;

namespace NeuRail.Core.Widgets;

/// <summary>Who the widget panel offers a widget to (R4.20, DEC-121). A workflow that holds the widget shows and runs it for everyone.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetAudience>))]
public enum WidgetAudience
{
    /// <summary>Offered in every view; the default.</summary>
    [JsonStringEnumMemberName("everyone")]
    Everyone,

    /// <summary>Offered in Expert view only, because a simpler widget does its job in Designer view.</summary>
    [JsonStringEnumMemberName("expert")]
    Expert,
}
