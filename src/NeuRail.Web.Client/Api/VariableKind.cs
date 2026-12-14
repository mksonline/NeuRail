using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>Whether a variable has a value set at design time or gets one during a run (Q18); JSON says <c>static</c> or <c>runtime</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VariableKind>))]
public enum VariableKind
{
    /// <summary>A value typed on the Variables page; runs read it and can't change it.</summary>
    [JsonStringEnumMemberName("static")]
    Static,

    /// <summary>No value at design time; a run sets it, as often as it likes, and the value lasts for that run (M7).</summary>
    [JsonStringEnumMemberName("runtime")]
    Runtime,
}
