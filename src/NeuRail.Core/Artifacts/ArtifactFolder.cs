namespace NeuRail.Core.Artifacts;

/// <summary>Which folder of a widget's artifact folder an artifact goes to (spec §2).</summary>
public enum ArtifactFolder
{
    /// <summary>What the widget read, fingerprinted and parsed: kinds <c>parsed</c>, <c>table</c>, <c>schema</c>.</summary>
    Sources,

    /// <summary>Decisions by rules or models, with evidence: kinds such as <c>facts</c>, <c>column-match</c>, <c>notes</c>.</summary>
    Inferences,

    /// <summary>Previews and media pieces: kinds such as <c>preview</c>, <c>thumb</c>, <c>voice</c>. Evicted first over the quota.</summary>
    Renders,

    /// <summary>Hand-offs to other widgets: kinds such as <c>package</c>, <c>render-plan</c>.</summary>
    Packages,

    /// <summary>
    /// Files a widget made for people (DEC-099): a deck, a video, a document. Each is the target of a <c>FileLink</c>
    /// output, delivered to a store only by Save to Store; evicted last over the quota.
    /// </summary>
    Files,
}
