using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>The assistants, project categories and project Configuration of the fake API (M6).</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The workspace's assistants.</summary>
    public List<AssistantDto> Assistants { get; } = [];

    /// <summary>The projects that use each assistant, by assistant id.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> AssistantUsage { get; } = [];

    /// <summary>What Test answers for every assistant.</summary>
    public AssistantTestDto AssistantTest { get; set; } = new(true, "llama3.2 answered through Local.", null, "Hello!");

    /// <summary>What listing a provider's models answers.</summary>
    public AssistantModelsDto AssistantModels { get; set; } = new(true, ["llama3.2", "qwen3:4b"], null, null);

    /// <summary>Adds an assistant as the server would: an Ollama on this computer unless told otherwise.</summary>
    /// <param name="name">The name.</param>
    /// <param name="credential">The name of its credential in the vault, if any.</param>
    /// <param name="model">Its model; empty for none.</param>
    /// <param name="role">The role's id, if any.</param>
    /// <param name="provider">The provider's kind id.</param>
    /// <param name="isLocal">Whether data stays on this computer or the private network.</param>
    /// <returns>The assistant.</returns>
    public AssistantDto AddAssistant(string name, string? credential = null, string model = "llama3.2", string? role = null, string provider = "ollama", bool isLocal = true)
    {
        var assistant = new AssistantDto(
            NextId(), name, null, provider, new Dictionary<string, string> { ["baseUrl"] = "http://localhost:11434" }, credential, model.Length == 0 ? [] : [model], isLocal,
            role, new Dictionary<string, string>(), null, null, null, Now, Now);
        Assistants.Add(assistant);
        return assistant;
    }

    /// <inheritdoc />
    public Task<AssistantPageDto> GetAssistantsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetAssistants {search}|{page}|{pageSize}", cancellationToken);
        var matches = Assistants
            .Where(item => string.IsNullOrWhiteSpace(search)
                || item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || item.Model.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var served = Math.Min(page, Math.Max(1, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new AssistantPageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    /// <remarks>Refuses a name in use, ignoring case, with the server's field problem.</remarks>
    public Task<AssistantDto> CreateAssistantAsync(AssistantInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateAssistant {input.Name}|{input.Provider}|{input.Credential}|{string.Join(',', input.Models ?? [])}|{input.Role}", cancellationToken);
        if (Assistants.Any(item => string.Equals(item.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException("The assistant has problems.", 400, new Dictionary<string, string[]> { ["name"] = [$"An assistant named \"{input.Name}\" already exists."] });
        }

        var assistant = AddAssistant(input.Name, input.Credential, string.Empty, input.Role, input.Provider) with
        {
            Description = input.Description,
            Settings = input.Settings ?? new Dictionary<string, string>(),
            Models = input.Models ?? [],
            RoleDials = input.RoleDials ?? new Dictionary<string, string>(),
            SystemPrompt = input.SystemPrompt,
            Temperature = input.Temperature,
            MaxOutputTokens = input.MaxOutputTokens,
        };
        Assistants[^1] = assistant;
        return Task.FromResult(assistant);
    }

    /// <inheritdoc />
    public Task<AssistantDto> UpdateAssistantAsync(Guid id, AssistantInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateAssistant {id}|{input.Name}|{input.Provider}|{input.Credential}|{string.Join(',', input.Models ?? [])}|{input.Role}", cancellationToken);
        var index = Assistants.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        Assistants[index] = Assistants[index] with
        {
            Name = input.Name,
            Description = input.Description,
            Provider = input.Provider,
            Settings = input.Settings ?? new Dictionary<string, string>(),
            Credential = input.Credential,
            Models = input.Models ?? [],
            Role = input.Role,
            RoleDials = input.RoleDials ?? new Dictionary<string, string>(),
            SystemPrompt = input.SystemPrompt,
            Temperature = input.Temperature,
            MaxOutputTokens = input.MaxOutputTokens,
        };
        return Task.FromResult(Assistants[index]);
    }

    /// <inheritdoc />
    public Task DeleteAssistantAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteAssistant {id}", cancellationToken);
        Assistants.RemoveAll(item => item.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<UsageDto> GetAssistantUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetAssistantUsage {id}", cancellationToken);
        return Task.FromResult(new UsageDto(AssistantUsage.TryGetValue(id, out var projects) ? projects : []));
    }

    /// <inheritdoc />
    public Task<AssistantTestDto> TestAssistantAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"TestAssistant {id}", cancellationToken);
        return Task.FromResult(AssistantTest);
    }

    /// <inheritdoc />
    public Task<AssistantModelsDto> ListAssistantModelsAsync(AssistantModelsInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ListAssistantModels {input.Provider}|{input.Credential}|{input.Settings?.GetValueOrDefault("baseUrl")}", cancellationToken);
        return Task.FromResult(AssistantModels);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetProjectCategoriesAsync(CancellationToken cancellationToken)
    {
        Record("GetProjectCategories", cancellationToken);
        return Task.FromResult<IReadOnlyList<string>>([.. Projects.Select(project => project.Category).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order()]);
    }

    /// <inheritdoc />
    public Task<ProjectDto> ConfigureProjectAsync(Guid id, ProjectConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Record($"ConfigureProject {id}|{configuration.DefaultAssistant}|{configuration.WidgetTimeoutSeconds}", cancellationToken);
        var index = Projects.FindIndex(project => project.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        Projects[index] = Projects[index] with { Configuration = configuration.IsEmpty() ? null : configuration };
        return Task.FromResult(Projects[index]);
    }
}
