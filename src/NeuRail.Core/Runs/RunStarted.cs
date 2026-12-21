using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>The run has started. Always the first event of a run.</summary>
/// <param name="RunId">The run's id.</param>
/// <param name="WorkflowId">The id of the workflow being run.</param>
public sealed record RunStarted(string RunId, string WorkflowId) : RunEvent
{
    /// <summary>Whether the run is a draft, a plan preview or a final (DEC-089); runs stored before M12.2 read as final. A final run's event leaves it out, so it reads as before.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public RunMode Mode { get; init; }

    /// <summary>The sample a draft renders; <see langword="null"/> in a final run.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SampleOptions? Sample { get; init; }
}
