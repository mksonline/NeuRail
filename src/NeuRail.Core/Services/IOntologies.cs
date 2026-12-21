using NeuRail.Core.Ontology;

namespace NeuRail.Core.Services;

/// <summary>
/// Reads the workspace's ontologies by name (C5, DEC-069), the way <see cref="IDocumentStores"/> reaches stores: a
/// widget's ontology field holds <c>$onto:Name</c> (<see cref="OntologyReference"/>), and the widget reads the document
/// through this service from <see cref="Widgets.IWidgetContext.Services"/>. Only the caller's workspace is reachable.
/// </summary>
public interface IOntologies
{
    /// <summary>Reads an ontology.</summary>
    /// <param name="name">The ontology's name, without <c>$onto:</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The document as last saved, or <see langword="null"/> when the workspace has no ontology by that name.</returns>
    Task<OntologyDocument?> FindAsync(string name, CancellationToken cancellationToken);
}
