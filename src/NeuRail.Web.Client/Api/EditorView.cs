using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>How the editor shows widgets (R1.50, Q25); JSON says <c>designer</c> or <c>expert</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EditorView>))]
public enum EditorView
{
    /// <summary>Advanced settings sit behind Auto chips that show the chosen value and why (the default).</summary>
    [JsonStringEnumMemberName("designer")]
    Designer,

    /// <summary>Every port and property, ready to change.</summary>
    [JsonStringEnumMemberName("expert")]
    Expert,
}
