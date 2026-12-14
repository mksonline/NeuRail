using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>How the list pages (projects, variables, API keys, document stores) show their items; JSON says <c>tiles</c> or <c>list</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ListView>))]
public enum ListView
{
    /// <summary>Coloured tiles with the widgets each project uses.</summary>
    [JsonStringEnumMemberName("tiles")]
    Tiles,

    /// <summary>A compact table, one row per project.</summary>
    [JsonStringEnumMemberName("list")]
    List,
}
