using System.Text.Json.Serialization;

namespace NeuRail.Core.Validation;

/// <summary>How serious a <see cref="ValidationIssue"/> is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IssueSeverity>))]
public enum IssueSeverity
{
    /// <summary>For information only, for example an older widget version that was migrated.</summary>
    [JsonStringEnumMemberName("info")]
    Info,

    /// <summary>Allowed, but probably not what the user wants; an import can continue ("Import anyway").</summary>
    [JsonStringEnumMemberName("warning")]
    Warning,

    /// <summary>Blocks the import, save or run until it is fixed.</summary>
    [JsonStringEnumMemberName("error")]
    Error,
}
