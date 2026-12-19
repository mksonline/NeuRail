using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>Creates or saves an ontology.</summary>
/// <param name="Name">The name, by the reference name rule.</param>
/// <param name="Description">An optional description, at most 200 characters.</param>
/// <param name="Format">The format of <paramref name="Document"/>.</param>
/// <param name="Document">The document, at most 512 KB; empty for a new, empty ontology.</param>
/// <param name="Version">On a save, the version opened; a save over a newer version is refused (409).</param>
/// <param name="Reason">Why a detail's sensitivity was lowered, when this save lowers one; kept in the audit log.</param>
/// <param name="Reset">The scope reset to the suggested baseline, when this save is a reset, for the audit log.</param>
public sealed record OntologyInputDto(
    string Name,
    string? Description,
    OntologyFormat Format,
    string Document,
    int? Version = null,
    string? Reason = null,
    string? Reset = null);
