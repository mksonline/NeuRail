using System.Text.Json.Serialization;

namespace NeuRail.Core.Widgets;

/// <summary>Where a widget property appears on the node card.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PropertyGroup>))]
public enum PropertyGroup
{
    /// <summary>Shown on the node card.</summary>
    [JsonStringEnumMemberName("basic")]
    Basic,

    /// <summary>Shown under "Additional parameters".</summary>
    [JsonStringEnumMemberName("advanced")]
    Advanced,
}
