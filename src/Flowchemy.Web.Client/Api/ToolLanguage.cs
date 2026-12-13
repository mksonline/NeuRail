using System.Text.Json.Serialization;

namespace Flowchemy.Web.Client.Api;

/// <summary>A tool's script language (R1.37); JSON says <c>powershell</c> or <c>python</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ToolLanguage>))]
public enum ToolLanguage
{
    /// <summary>PowerShell 7 (<c>pwsh</c>).</summary>
    [JsonStringEnumMemberName("powershell")]
    PowerShell,

    /// <summary>Python 3.</summary>
    [JsonStringEnumMemberName("python")]
    Python,
}
