using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>A workspace ontology with its document and suggested baseline (DEC-069).</summary>
/// <param name="Id">The ontology id.</param>
/// <param name="Name">The name widgets refer to as <c>$onto:Name</c>.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Format">The format the document was last saved in.</param>
/// <param name="Document">The document as last saved.</param>
/// <param name="Suggested">The suggested baseline as YAML; <see langword="null"/> before the first suggestion.</param>
/// <param name="SuggestedAt">When the baseline was last refreshed.</param>
/// <param name="CreatedAt">When the ontology was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
/// <param name="UpdatedBy">Who last changed it.</param>
/// <param name="Version">The version a save must name.</param>
/// <param name="Layout">The graph's picture as JSON (<see cref="OntologyLayout"/>); <see langword="null"/> until someone moved a thing.</param>
public sealed record OntologyDto(
    Guid Id,
    string Name,
    string? Description,
    OntologyFormat Format,
    string Document,
    string? Suggested,
    DateTime? SuggestedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? UpdatedBy,
    int Version,
    string? Layout = null)
{
    /// <summary>
    /// What people said on the ontology's sources, as YAML: one thing per table or file (<see cref="OntologyLayers.Over"/>
    /// lays it under the document); <see langword="null"/> when nobody said anything.
    /// </summary>
    public string? Layers { get; init; }
}
