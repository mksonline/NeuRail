using System.Text.Json.Serialization;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// What a widget decided by a rule or a model, with its evidence (spec §5, DEC-093), so the Decisions view can explain it
/// and the user can correct it (<see cref="Override"/>). One subject's inferences are kept together as an
/// <c>inferences/&lt;subject&gt;--decisions</c> artifact (<see cref="Inferences"/>).
/// </summary>
/// <param name="Subject">What it is about, an artifact subject such as <c>contract-a-txt.renewal</c>.</param>
/// <param name="Kind">What kind of decision, an artifact kind such as <c>value</c> or <c>column-match</c>.</param>
/// <param name="Question">The question it answers, in plain words.</param>
/// <param name="Answer">What was decided, as text; <see langword="null"/> when the answer is "not stated".</param>
/// <param name="Method">How: <c>rule:&lt;name&gt;@&lt;version&gt;</c> or <c>model:&lt;model id&gt;</c>.</param>
public sealed record Inference(string Subject, string Kind, string Question, string? Answer, string Method)
{
    /// <summary>The most alternatives kept.</summary>
    public const int MaxAlternatives = 5;

    /// <summary>The most evidence items kept.</summary>
    public const int MaxEvidence = 5;

    /// <summary>The longest question, answer, alternative, evidence text or correction kept; longer text is cut.</summary>
    public const int MaxTextLength = 1000;

    /// <summary>How sure, from 0 to 1, when known.</summary>
    public double? Confidence { get; init; }

    /// <summary>Other answers it considered, best first.</summary>
    public IReadOnlyList<InferenceAlternative> Alternatives { get; init; } = [];

    /// <summary>Where the answer came from, such as a cited line.</summary>
    public IReadOnlyList<InferenceEvidence> Evidence { get; init; } = [];

    /// <summary>
    /// The SHA-256 of the input that asks the question (such as a document's text and the field): a correction made
    /// against another anchor no longer applies (<see cref="Override.BasedOn"/>, stale).
    /// </summary>
    public string Anchor { get; init; } = string.Empty;

    /// <summary>Whether it stands as inferred, was confirmed or overridden by the user, or a correction went stale.</summary>
    public InferenceStatus Status { get; init; } = InferenceStatus.Inferred;

    /// <summary>The issue code it raised, such as <c>FCH6004</c>, if any.</summary>
    public string? Warning { get; init; }

    /// <summary>The value the user's correction put in its place, when one applied.</summary>
    public string? Correction { get; init; }
}

/// <summary>Another answer an inference considered.</summary>
/// <param name="Value">The answer, as text.</param>
/// <param name="Score">How good, from 0 to 1.</param>
public sealed record InferenceAlternative(string Value, double Score);

/// <summary>Where an inference's answer came from.</summary>
/// <param name="Source">What it points at, such as <c>contract-a.txt › line 12</c>.</param>
/// <param name="Text">The words there, if any.</param>
public sealed record InferenceEvidence(string Source, string? Text = null);

/// <summary>Where an inference stands (spec §5).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InferenceStatus>))]
public enum InferenceStatus
{
    /// <summary>As the rule or model decided it.</summary>
    [JsonStringEnumMemberName("inferred")]
    Inferred,

    /// <summary>The user confirmed it (<see cref="OverrideAction.Confirm"/>).</summary>
    [JsonStringEnumMemberName("confirmed")]
    Confirmed,

    /// <summary>The user's correction replaced it (Choose, Edit or Regenerate).</summary>
    [JsonStringEnumMemberName("overridden")]
    Overridden,

    /// <summary>The user rejected it (<see cref="OverrideAction.Reject"/>): the run stops until the input changes.</summary>
    [JsonStringEnumMemberName("rejected")]
    Rejected,

    /// <summary>A correction was made against an input that has changed since, so it wasn't applied.</summary>
    [JsonStringEnumMemberName("stale")]
    Stale,
}
