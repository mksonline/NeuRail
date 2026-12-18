using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>Asks for a sample check, or a Peek at one thing, of a document as the editor holds it.</summary>
/// <param name="Document">The document, at most 512 KB.</param>
/// <param name="Format">Its format.</param>
/// <param name="Thing">For Peek: the thing to show.</param>
public sealed record OntologySampleDto(string Document, OntologyFormat Format, string? Thing = null);
