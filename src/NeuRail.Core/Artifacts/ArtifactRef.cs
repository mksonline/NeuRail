using NeuRail.Core.Data;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// A kept artifact (DEC-092). NeuRail finds it by <see cref="Id"/> and <see cref="Hash"/>, never by its path, so a renamed
/// widget or project breaks nothing.
/// </summary>
/// <param name="Id">The catalog's id.</param>
/// <param name="Name">The id shown to people (spec §3), such as <c>steering/presentation/notes/slide-03@9f2c1a7b</c>.</param>
/// <param name="Hash">The SHA-256 of its bytes.</param>
/// <param name="Folder">Its folder.</param>
/// <param name="Subject">Its subject.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="MediaType">Its media type.</param>
/// <param name="Size">Its size in bytes.</param>
public sealed record ArtifactRef(string Id, string Name, string Hash, ArtifactFolder Folder, string Subject, string Kind, string MediaType, long Size)
{
    /// <summary>Its variant, if any.</summary>
    public string? Qualifier { get; init; }

    /// <summary>The highest sensitivity of what it was made from, when known.</summary>
    public Sensitivity? Sensitivity { get; init; }
}
