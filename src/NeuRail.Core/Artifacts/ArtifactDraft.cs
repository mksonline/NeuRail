using System.Text;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// An artifact a widget asks its <see cref="IArtifactStore"/> to keep (DEC-092): where it goes, what it is about, its
/// media type and its bytes. <see cref="ArtifactNames.Problem"/> says what a store refuses.
/// </summary>
/// <param name="Folder">The folder it goes to.</param>
/// <param name="Subject">What it is about, most general first: <c>deck</c>, <c>slide-03</c>, <c>contract-a-pdf</c>.</param>
/// <param name="Kind">What kind of artifact it is, from its folder's vocabulary (spec §3): <c>parsed</c>, <c>facts</c>, <c>preview</c>.</param>
/// <param name="MediaType">Its media type, such as <c>application/json</c>; it gives the file's extension.</param>
/// <param name="Content">Its bytes. Kept as given: a file never changes after it is written.</param>
public sealed record ArtifactDraft(ArtifactFolder Folder, string Subject, string Kind, string MediaType, ReadOnlyMemory<byte> Content)
{
    /// <summary>An optional variant, such as <c>en-ca</c> or <c>thumb</c>.</summary>
    public string? Qualifier { get; init; }

    /// <summary>The key a later run finds it by; <see langword="null"/> keeps it as a record of the run only.</summary>
    public ArtifactKey? Key { get; init; }

    /// <summary>The highest sensitivity of what it was made from; <see langword="null"/> when none is known.</summary>
    public Sensitivity? Sensitivity { get; init; }

    /// <summary>A JSON artifact, written in canonical form (<see cref="CanonicalJson"/>), so the same content has the same hash.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="content">The JSON.</param>
    /// <returns>The draft.</returns>
    public static ArtifactDraft Json(ArtifactFolder folder, string subject, string kind, JsonNode? content) =>
        new(folder, subject, kind, "application/json", CanonicalJson.Serialize(content));

    /// <summary>A text artifact, UTF-8.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="text">The text.</param>
    /// <param name="mediaType">The media type: <c>text/plain</c> by default; <c>image/svg+xml</c> for an SVG.</param>
    /// <returns>The draft.</returns>
    public static ArtifactDraft Text(ArtifactFolder folder, string subject, string kind, string text, string mediaType = "text/plain")
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(folder, subject, kind, mediaType, Encoding.UTF8.GetBytes(text));
    }
}
