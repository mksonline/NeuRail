using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// Hands a Data Map's linked sources to the ontology page it opens (in memory, never in the address): the page drafts
/// them when it opens, so "link the sources, open the map" is all a user does. Also remembers where to go back.
/// </summary>
public sealed class OntologyMapLaunch
{
    private readonly Dictionary<Guid, (IReadOnlyList<OntologySourceDto> Sources, string? ReturnUrl)> _pending = [];

    /// <summary>Leaves sources for an ontology's page to draft.</summary>
    /// <param name="ontology">The ontology id.</param>
    /// <param name="sources">The sources, at most 10.</param>
    /// <param name="returnUrl">The page to go back to, such as the project.</param>
    public void Leave(Guid ontology, IReadOnlyList<OntologySourceDto> sources, string? returnUrl) => _pending[ontology] = (sources, returnUrl);

    /// <summary>Takes the sources left for an ontology, once.</summary>
    /// <param name="ontology">The ontology id.</param>
    /// <returns>The sources and the way back, or empty.</returns>
    public (IReadOnlyList<OntologySourceDto> Sources, string? ReturnUrl) Take(Guid ontology) =>
        _pending.Remove(ontology, out var found) ? found : ([], null);
}
