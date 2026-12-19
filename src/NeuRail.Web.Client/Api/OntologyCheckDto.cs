using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>Asks the server to check a document against the workspace: its sources, columns and imports.</summary>
/// <param name="Document">The document, at most 512 KB.</param>
/// <param name="Format">Its format.</param>
/// <param name="Id">The ontology it belongs to, for its suggested baseline; empty for a new one.</param>
public sealed record OntologyCheckDto(string Document, OntologyFormat Format, Guid? Id = null);
