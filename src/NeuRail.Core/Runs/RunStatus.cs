using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>How a run ended.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunStatus>))]
public enum RunStatus
{
    /// <summary>Every widget ran successfully.</summary>
    [JsonStringEnumMemberName("succeeded")]
    Succeeded,

    /// <summary>The checks before the run found errors, or a widget failed.</summary>
    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>The run was cancelled before it finished.</summary>
    [JsonStringEnumMemberName("cancelled")]
    Cancelled,
}
