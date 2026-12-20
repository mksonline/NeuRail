using System.Text.Json.Serialization;
using NeuRail.Core.Artifacts;

namespace NeuRail.Core.Data;

/// <summary>
/// A file a widget made, kept in the workspace (DEC-099): the value of the <c>file</c> data type. Widgets that make files
/// output links instead of writing to a user's store; Save to Store delivers linked files to a store, and the Step
/// Inspector and the Artifacts view download them. The bytes stay in the artifact store, so a link only works inside the
/// project and workflow that made it.
/// </summary>
/// <param name="Name">The file's name, such as <c>steering-q3.handout.pdf</c>: the artifact's subject with the media type's extension.</param>
/// <param name="Artifact">The kept file.</param>
public sealed record FileLink(string Name, ArtifactRef Artifact)
{
    /// <summary>
    /// The family the file belongs to, such as <c>steering-q3</c> for both <c>steering-q3.pptx</c> and
    /// <c>steering-q3.handout.pdf</c>: Save to Store saves a family under one free name. By default the name without its
    /// extension.
    /// </summary>
    public string Family
    {
        get => field ?? Stem(Name);
        init;
    }

    /// <summary>The artifact's id.</summary>
    [JsonIgnore]
    public string Id => Artifact.Id;

    /// <summary>The file's media type.</summary>
    [JsonIgnore]
    public string MediaType => Artifact.MediaType;

    /// <summary>The file's size in bytes.</summary>
    [JsonIgnore]
    public long Size => Artifact.Size;

    /// <summary>The highest label of what the file was made from, when known.</summary>
    [JsonIgnore]
    public Sensitivity? Sensitivity => Artifact.Sensitivity;

    /// <summary>The file's name for a kept artifact: its subject and its media type's extension.</summary>
    /// <param name="artifact">The kept file.</param>
    /// <returns>The name, such as <c>steering-q3.handout.pdf</c>.</returns>
    public static string NameOf(ArtifactRef artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return artifact.Subject + "." + ArtifactNames.Extension(artifact.MediaType);
    }

    /// <summary>The part of the name a family adds its extensions to: the name without its last extension.</summary>
    /// <param name="name">The file's name.</param>
    /// <returns>The stem.</returns>
    public static string Stem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }
}
