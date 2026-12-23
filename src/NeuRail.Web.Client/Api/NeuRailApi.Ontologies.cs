using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Api;

/// <summary>The ontology calls of <see cref="NeuRailApi"/>.</summary>
public sealed partial class NeuRailApi
{
    /// <inheritdoc />
    public Task<OntologyPageDto> GetOntologiesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"ontologies?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<OntologyPageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OntologyDto> GetOntologyAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<OntologyDto>(HttpMethod.Get, $"ontologies/{id}", null, cancellationToken);

    /// <inheritdoc />
    public Task<OntologyDto> CreateOntologyAsync(OntologyInputDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyDto>(HttpMethod.Post, "ontologies", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologyDto> UpdateOntologyAsync(Guid id, OntologyInputDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyDto>(HttpMethod.Put, $"ontologies/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task SaveOntologyLayoutAsync(Guid id, OntologyLayoutDto input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"ontologies/{id}/layout", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteOntologyAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"ontologies/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<OntologyUsageDto> GetOntologyUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<OntologyUsageDto>(HttpMethod.Get, $"ontologies/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<OntologyDto> ImportOntologyAsync(OntologyImportDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyDto>(HttpMethod.Post, "ontologies/import", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologyCheckResultDto> CheckOntologyAsync(OntologyCheckDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyCheckResultDto>(HttpMethod.Post, "ontologies/check", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologyDto> RefreshOntologySuggestionsAsync(Guid id, OntologyRefreshDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyDto>(HttpMethod.Post, $"ontologies/{id}/refresh-suggestions", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologySampleReport> CheckOntologySamplesAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologySampleReport>(HttpMethod.Post, $"ontologies/{id}/samples", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologyPeek> PeekOntologyAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyPeek>(HttpMethod.Post, $"ontologies/{id}/peek", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<OntologyInterpretResultDto> InterpretOntologyAsync(Guid id, OntologyInterpretDto input, CancellationToken cancellationToken) =>
        SendAsync<OntologyInterpretResultDto>(HttpMethod.Post, $"ontologies/{id}/interpret", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<SourceDescriptionsDto> DescribeSourceAsync(SourceDescriptionRequestDto input, CancellationToken cancellationToken) =>
        SendAsync<SourceDescriptionsDto>(HttpMethod.Post, "source-descriptions", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<SourceDescriptionsDto> SaveSourceAsync(SourceDocumentInputDto input, CancellationToken cancellationToken) =>
        SendAsync<SourceDescriptionsDto>(HttpMethod.Put, "source-descriptions", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);
}
