using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>The colour theme of the app; JSON says <c>light</c> or <c>dark</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThemeMode>))]
public enum ThemeMode
{
    /// <summary>Dark text on light backgrounds.</summary>
    [JsonStringEnumMemberName("light")]
    Light,

    /// <summary>Light text on dark backgrounds.</summary>
    [JsonStringEnumMemberName("dark")]
    Dark,
}
