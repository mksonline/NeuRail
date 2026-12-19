using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>How the editor's widget panel opens (R1.26, R1.30); JSON says <c>floating</c> or <c>docked</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<WidgetPanelMode>))]
public enum WidgetPanelMode
{
    /// <summary>Over the canvas, opened with + and closed again (the default).</summary>
    [JsonStringEnumMemberName("floating")]
    Floating,

    /// <summary>Pinned at the left of the canvas, which makes room for it.</summary>
    [JsonStringEnumMemberName("docked")]
    Docked,
}
