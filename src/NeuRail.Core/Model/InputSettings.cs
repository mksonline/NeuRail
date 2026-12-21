using System.Text.Json.Serialization;

namespace NeuRail.Core.Model;

/// <summary>
/// How one input port of a node takes several links (R1.48, DEC-045): its named inputs, how their values are combined
/// and what happens when one of the sources fails. Every field is optional, so files without it keep their meaning.
/// </summary>
public sealed record InputSettings
{
    /// <summary>
    /// The named inputs added with "+ input", in the order the card shows them. Each is a port id-like name
    /// (a lowercase letter, then letters and digits, at most 64), unique within the input.
    /// </summary>
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>How the linked values are combined; <see cref="InputCombine.List"/> when omitted.</summary>
    public InputCombine? Combine { get; init; }

    /// <summary>What happens when one of the linked sources fails; <see cref="SourceFailure.Wait"/> when omitted.</summary>
    public SourceFailure? IfSourceFails { get; init; }
}

/// <summary>How an input that takes several links combines their values (DEC-045).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InputCombine>))]
public enum InputCombine
{
    /// <summary>The values as a list, in link order (the default).</summary>
    [JsonStringEnumMemberName("list")]
    List,

    /// <summary>The values joined into one, in link order.</summary>
    [JsonStringEnumMemberName("concatenate")]
    Concatenate,

    /// <summary>The values merged by their input names.</summary>
    [JsonStringEnumMemberName("mergeByName")]
    MergeByName,

    /// <summary>The values paired up by position.</summary>
    [JsonStringEnumMemberName("zip")]
    Zip,
}

/// <summary>What an input that takes several links does when one of its sources fails (DEC-045).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SourceFailure>))]
public enum SourceFailure
{
    /// <summary>Waits until every source has finished; a failed source then fails the widget (the default).</summary>
    [JsonStringEnumMemberName("wait")]
    Wait,

    /// <summary>Continues with the sources that succeeded and reports a warning.</summary>
    [JsonStringEnumMemberName("continue")]
    Continue,

    /// <summary>Fails the widget as soon as one source fails, without waiting for the others.</summary>
    [JsonStringEnumMemberName("stop")]
    Stop,
}
