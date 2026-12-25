using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>The ontology calls of the fake API: ontologies kept in memory, as the server keeps them.</summary>
public sealed partial class FakeNeuRailApi : IOntologyApi
{
    /// <summary>The ontologies, in the order the server returns them.</summary>
    public List<OntologyDto> OntologyList { get; } = [];

    /// <summary>The workflows that use each ontology, by id.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> OntologyUsage { get; } = [];

    /// <summary>What Refresh suggestions sets as the suggested baseline (YAML).</summary>
    public string? RefreshedSuggestion { get; set; }

    /// <summary>What a sample check returns.</summary>
    public OntologySampleReport SampleReport { get; set; } = new([], []);

    /// <summary>What Peek returns, by thing.</summary>
    public Dictionary<string, OntologyPeek> Peeks { get; } = [];

    /// <summary>What the helper model proposes for a sentence.</summary>
    public IReadOnlyList<string> InterpretedLines { get; set; } = [];

    /// <summary>The pictures saved, in order.</summary>
    public List<OntologyLayout> SavedLayouts { get; } = [];

    /// <summary>The last document a sample check or Peek sent.</summary>
    public OntologySampleDto? LastSample { get; private set; }

    /// <summary>The last input a save sent.</summary>
    public OntologyInputDto? LastOntologySave { get; private set; }

    /// <summary>Adds an ontology as the server would hold it.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="document">Its YAML.</param>
    /// <param name="suggested">Its suggested baseline (YAML), if any.</param>
    /// <returns>The ontology.</returns>
    public OntologyDto AddOntology(string name, string document, string? suggested = null)
    {
        var ontology = new OntologyDto(NextId(), name, null, OntologyFormat.Yaml, document, suggested, suggested is null ? null : Now, Now, Now, "ada@neurail.test", 1);
        OntologyList.Add(ontology);
        return ontology;
    }

    /// <inheritdoc />
    public Task<OntologyPageDto> GetOntologiesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetOntologies {search}|{page}|{pageSize}", cancellationToken);
        var matches = OntologyList
            .Where(ontology => string.IsNullOrWhiteSpace(search) || ontology.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(Summary)
            .ToList();
        var served = Math.Max(1, Math.Min(page, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new OntologyPageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    public Task<OntologyDto> GetOntologyAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetOntology {id}", cancellationToken);
        return Task.FromResult(Find(id));
    }

    /// <inheritdoc />
    public Task<OntologyDto> CreateOntologyAsync(OntologyInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateOntology {input.Name}", cancellationToken);
        var document = input.Document.Length == 0 ? $"id: https://neurail.local/onto/{input.Name}\nname: {input.Name}\n" : input.Document;
        var ontology = AddOntology(input.Name, document) with { Description = input.Description };
        OntologyList[^1] = ontology;
        return Task.FromResult(ontology);
    }

    /// <inheritdoc />
    public Task SaveOntologyLayoutAsync(Guid id, OntologyLayoutDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record("SaveOntologyLayout", cancellationToken);
        SavedLayouts.Add(OntologyLayout.Read(input.Layout));
        var index = OntologyList.FindIndex(ontology => ontology.Id == id);
        OntologyList[index] = OntologyList[index] with { Layout = input.Layout };
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<OntologyDto> UpdateOntologyAsync(Guid id, OntologyInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateOntology {input.Name}|{input.Format}|{input.Version}|{input.Reset}", cancellationToken);
        LastOntologySave = input;
        var index = OntologyList.FindIndex(ontology => ontology.Id == id);
        if (OntologyList[index].Version != input.Version)
        {
            throw new ApiException("Conflict", 409);
        }

        OntologyList[index] = OntologyList[index] with
        {
            Name = input.Name,
            Description = input.Description,
            Format = input.Format,
            Document = input.Document,
            Version = OntologyList[index].Version + 1,
        };
        return Task.FromResult(OntologyList[index]);
    }

    /// <inheritdoc />
    public Task DeleteOntologyAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteOntology {id}", cancellationToken);
        OntologyList.RemoveAll(ontology => ontology.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<OntologyUsageDto> GetOntologyUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetOntologyUsage {id}", cancellationToken);
        return Task.FromResult(new OntologyUsageDto(OntologyUsage.TryGetValue(id, out var workflows) ? workflows : []));
    }

    /// <summary>What the server asks when an import gives no reason (R7.14); <see langword="null"/> for nothing.</summary>
    public string? AsksWhyOnImport { get; set; }

    /// <summary>The reason the last import gave.</summary>
    public string? ImportReason { get; private set; }

    /// <inheritdoc />
    public Task<OntologyDto> ImportOntologyAsync(OntologyImportDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ImportOntology {input.FileName}|{input.Name}", cancellationToken);
        if (AsksWhyOnImport is { } question && input.Reason is null)
        {
            throw new ApiException("The ontology can't be saved.", 400, new Dictionary<string, string[]> { ["reason"] = [question] });
        }

        ImportReason = input.Reason;
        return Task.FromResult(AddOntology(input.Name ?? Path.GetFileNameWithoutExtension(input.FileName), input.Content));
    }

    /// <inheritdoc />
    public Task<OntologyCheckResultDto> CheckOntologyAsync(OntologyCheckDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record("CheckOntology", cancellationToken);
        var result = OntologyValidator.Default.Check(input.Document, input.Format);
        return Task.FromResult(new OntologyCheckResultDto([.. result.Issues.Select(issue => new OntologyIssueDto(issue, result.Positions.Find(issue.Path)))]));
    }

    /// <inheritdoc />
    public Task<OntologyDto> RefreshOntologySuggestionsAsync(Guid id, OntologyRefreshDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"RefreshOntologySuggestions {string.Join(",", input.Sources.Select(source => source.Path is null ? source.Name : $"{source.Name}/{source.Path}"))}", cancellationToken);
        var index = OntologyList.FindIndex(ontology => ontology.Id == id);
        OntologyList[index] = OntologyList[index] with { Suggested = RefreshedSuggestion, SuggestedAt = Now };
        return Task.FromResult(OntologyList[index]);
    }

    /// <inheritdoc />
    public Task<OntologySampleReport> CheckOntologySamplesAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken)
    {
        Record($"CheckOntologySamples {id}", cancellationToken);
        LastSample = input;
        return Task.FromResult(SampleReport);
    }

    /// <inheritdoc />
    public Task<OntologyPeek> PeekOntologyAsync(Guid id, OntologySampleDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"PeekOntology {input.Thing}", cancellationToken);
        LastSample = input;
        return Peeks.TryGetValue(input.Thing ?? string.Empty, out var peek)
            ? Task.FromResult(peek)
            : throw new ApiException("The request has problems.", 400, new Dictionary<string, string[]> { ["thing"] = [$"{input.Thing} doesn't say where it lives yet."] });
    }

    /// <inheritdoc />
    public Task<OntologyInterpretResultDto> InterpretOntologyAsync(Guid id, OntologyInterpretDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"InterpretOntology {input.Assistant}|{input.Text}", cancellationToken);
        return Task.FromResult(new OntologyInterpretResultDto(InterpretedLines));
    }

    private static OntologySummaryDto Summary(OntologyDto ontology)
    {
        var document = OntologySerializer.Read(ontology.Document, ontology.Format).Document;
        var things = document?.Classes.Count ?? 0;
        var drafts = document?.Classes.Values.Count(thing => !thing.IsConfirmed) ?? 0;
        return new OntologySummaryDto(ontology.Id, ontology.Name, ontology.Description, things, drafts, ontology.Suggested is not null, ontology.UpdatedAt, ontology.UpdatedBy);
    }

    private OntologyDto Find(Guid id) =>
        OntologyList.FirstOrDefault(ontology => ontology.Id == id) ?? throw new ApiException("Not found", 404);

    /// <summary>What <see cref="DescribeSourceAsync"/> answers; <see langword="null"/> for a source the workspace doesn't have.</summary>
    public SourceDescriptionsDto? Described { get; set; }

    /// <summary>What was asked last.</summary>
    public SourceDescriptionRequestDto? LastDescribed { get; private set; }

    /// <inheritdoc />
    public Task<SourceDescriptionsDto> DescribeSourceAsync(SourceDescriptionRequestDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"DescribeSource {input.Source}", cancellationToken);
        LastDescribed = input;
        return Described is { } described ? Task.FromResult(described) : throw new ApiException("Not found", 404);
    }

    /// <summary>What was saved last.</summary>
    public SourceDocumentInputDto? LastSourceSaved { get; private set; }

    /// <summary>Answers a save like the server: the same document, one version on, with nothing left to look at.</summary>
    /// <inheritdoc />
    public Task<SourceDescriptionsDto> SaveSourceAsync(SourceDocumentInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"SaveSource {input.Source}", cancellationToken);
        LastSourceSaved = input;
        Described = Described! with
        {
            Document = OntologySerializer.Write(OntologySerializer.Read(input.Document, input.Format).Document!, OntologyFormat.Yaml),
            Objects = [.. Described.Objects.Select(each => each with { Version = each.Version + 1, Change = null, Moved = false, Marks = [] })],
        };
        return Task.FromResult(Described);
    }
}
