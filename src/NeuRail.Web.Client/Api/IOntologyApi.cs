using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>The workspace's ontologies through <c>/api/v1/ontologies</c> (DEC-069).</summary>
public interface IOntologyApi
{
    /// <summary>Lists the ontologies a page at a time.</summary>
    /// <param name="search">Text to find in names and descriptions; empty for all.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="pageSize">Ontologies per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page.</returns>
    Task<OntologyPageDto> GetOntologiesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Reads an ontology with its document and suggested baseline.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ontology.</returns>
    Task<OntologyDto> GetOntologyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Creates an ontology.</summary>
    /// <param name="input">Its name, format and document.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ontology created.</returns>
    Task<OntologyDto> CreateOntologyAsync(OntologyInputDto input, CancellationToken cancellationToken);

    /// <summary>Saves an ontology over the version it was opened at; a newer version is a 409.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">Its name, format, document and the version opened.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ontology saved.</returns>
    Task<OntologyDto> UpdateOntologyAsync(Guid id, OntologyInputDto input, CancellationToken cancellationToken);

    /// <summary>Keeps where the graph shows an ontology's things. The ontology's version stays as it is.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">The picture.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is saved.</returns>
    Task SaveOntologyLayoutAsync(Guid id, OntologyLayoutDto input, CancellationToken cancellationToken);

    /// <summary>Deletes an ontology; refused (409) while workflows use it.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteOntologyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the workflows that use an ontology, for the edit warning.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The workflows.</returns>
    Task<OntologyUsageDto> GetOntologyUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Imports a YAML or JSON file as a new ontology.</summary>
    /// <param name="input">The file's name and text.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ontology created.</returns>
    Task<OntologyDto> ImportOntologyAsync(OntologyImportDto input, CancellationToken cancellationToken);

    /// <summary>Checks a document against the workspace's sources and imports.</summary>
    /// <param name="input">The document.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The problems.</returns>
    Task<OntologyCheckResultDto> CheckOntologyAsync(OntologyCheckDto input, CancellationToken cancellationToken);

    /// <summary>Refreshes an ontology's suggested baseline from its sources.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">The sources.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The ontology with its new baseline.</returns>
    Task<OntologyDto> RefreshOntologySuggestionsAsync(Guid id, OntologyRefreshDto input, CancellationToken cancellationToken);

    /// <summary>Checks a document on real data: each link's match and the rules the sample breaks (layer 4).</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">The document as the editor holds it.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The links' matches and the problems found.</returns>
    Task<OntologySampleReport> CheckOntologySamplesAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken);

    /// <summary>Peeks at a few rows of one thing, Confidential details masked.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">The document and the thing.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The rows.</returns>
    Task<OntologyPeek> PeekOntologyAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken);

    /// <summary>Asks a helper model to rewrite a sentence as Data Map commands.</summary>
    /// <param name="id">The ontology id.</param>
    /// <param name="input">The sentence and the assistant.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The proposed lines.</returns>
    Task<OntologyInterpretResultDto> InterpretOntologyAsync(Guid id, OntologyInterpretDto input, CancellationToken cancellationToken);

    /// <summary>Asks what is known of the table or file a widget reads (R6.7).</summary>
    /// <param name="input">What the widget reads.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The description: names, types and tags, never a value.</returns>
    Task<SourceDescriptionsDto> DescribeSourceAsync(SourceDescriptionRequestDto input, CancellationToken cancellationToken);

    /// <summary>Saves what a person says about tables or files (R6.8); an unchanged document accepts what the source is now.</summary>
    /// <param name="input">The document and what it was opened with.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The description as it is after the save.</returns>
    Task<SourceDescriptionsDto> SaveSourceAsync(SourceDocumentInputDto input, CancellationToken cancellationToken);
}
