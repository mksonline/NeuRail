using System.Runtime.CompilerServices;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>
/// An in-memory <see cref="INeuRailApi"/> for page tests: it keeps the data the pages change, records every call
/// with its cancellation token, fails a method on request, and hands out predictable ids and times.
/// </summary>
public sealed partial class FakeNeuRailApi : INeuRailApi, IEditorApi
{
    /// <summary>The time every created or changed item gets.</summary>
    public static readonly DateTime Now = new(2026, 11, 1, 9, 30, 0, DateTimeKind.Utc);

    private readonly Dictionary<string, Exception> _failures = new(StringComparer.Ordinal);
    private int _lastId;

    /// <summary>The signed-in account; changes update it as the server would.</summary>
    public AccountDto Account { get; set; } = new("ada@neurail.test", false, "ada@neurail.test", false, null, null, null, true);

    /// <summary>The projects, in the order the server returns them.</summary>
    public List<ProjectDto> Projects { get; } = [];

    /// <summary>The variables, in the order the server returns them (by name).</summary>
    public List<VariableDto> Variables { get; } = [];

    /// <summary>The projects that use each variable, by variable id; none when there is no entry.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> VariableUsage { get; } = [];

    /// <summary>The workspace's API keys, without values, as the server lists them.</summary>
    public List<ApiKeyDto> ApiKeys { get; } = [];

    /// <summary>The projects that use each API key, by key id.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> ApiKeyUsage { get; } = [];

    public Dictionary<Guid, IReadOnlyList<string>> ApiKeyAssistants { get; } = [];

    /// <summary>The workspace's document stores.</summary>
    public List<DocumentStoreDto> DocumentStores { get; } = [];

    /// <summary>The projects that use each store, by store id.</summary>
    public Dictionary<Guid, IReadOnlyList<string>> DocumentStoreUsage { get; } = [];

    /// <summary>What the server offers for stores: a local root named Documents, a network root and OneDrive.</summary>
    public DocumentStoreSetupDto DocumentStoreSetup { get; set; } =
        new([new StoreRootDto("Documents", false), new StoreRootDto("Team share", true)], true, 20 * 1024 * 1024, [".md", ".txt"]);

    /// <summary>What Browse answers, by store id and folder; a missing entry is an empty folder.</summary>
    public Dictionary<(Guid Store, string Path), IReadOnlyList<StoreEntryDto>> StoreFolders { get; } = [];

    /// <summary>What Test answers.</summary>
    public StoreTestDto StoreTest { get; set; } = new(true, "The folder can be read.");

    /// <summary>The search index <see cref="GetSearchIndexAsync"/> returns and the setters change.</summary>
    public SearchIndexDto SearchIndex { get; set; } = new(null, null, null, 0, 0);

    /// <summary>What <see cref="BuildSearchIndexAsync"/> reports.</summary>
    public IReadOnlyList<IndexFileProblemDto> BuildProblems { get; set; } = [];

    /// <summary>The files per project.</summary>
    public Dictionary<Guid, List<StoredFileDto>> Files { get; } = [];

    /// <summary>The uploads received, with their content.</summary>
    public List<(Guid ProjectId, string FileName, byte[] Content)> Uploads { get; } = [];

    /// <summary>The credential kinds.</summary>
    public List<CredentialKindDto> Kinds { get; } = [];

    /// <summary>The credentials.</summary>
    public List<CredentialDto> Credentials { get; } = [];

    /// <summary>Every credential input received by create and update, in order.</summary>
    public List<CredentialInputDto> SavedCredentials { get; } = [];

    /// <summary>The Test result per credential; a passing result when there is none.</summary>
    public Dictionary<Guid, CredentialTestDto> TestResults { get; } = [];

    /// <summary>The limits.</summary>
    public LimitsDto Limits { get; set; } = new(20 * 1024 * 1024, [".md", ".txt"]);

    /// <summary>Every call, as its method name plus its main argument.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The cancellation token of every call, in order.</summary>
    public List<CancellationToken> Tokens { get; } = [];

    /// <summary>Every preferences change received, in order.</summary>
    public List<PreferencesChangeDto> SavedPreferences { get; } = [];

    /// <summary>A delete finishes only once this task has, for tests that look at a page while a delete runs.</summary>
    public Task DeleteProjectHold { get; set; } = Task.CompletedTask;

    /// <summary>Replaces the project list's answer, for tests that control when it arrives.</summary>
    public Func<string?, CancellationToken, Task<ProjectPageDto>>? ProjectsAnswer { get; set; }

    /// <summary>Makes every call to <paramref name="method"/> throw <paramref name="exception"/>.</summary>
    /// <param name="method">The method name, such as <c>nameof(INeuRailApi.GetProjectsAsync)</c>.</param>
    /// <param name="exception">The failure.</param>
    public void FailWith(string method, Exception exception) => _failures[method] = exception;

    /// <summary>Lets <paramref name="method"/> work again.</summary>
    /// <param name="method">The method name.</param>
    public void Succeed(string method) => _failures.Remove(method);

    /// <summary>A new predictable id.</summary>
    /// <returns>The id.</returns>
    public Guid NextId() => new(++_lastId, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]);

    /// <summary>Adds a project.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="description">Its description.</param>
    /// <param name="widgets">The widget types it uses.</param>
    /// <param name="category">Its category.</param>
    /// <returns>The project.</returns>
    public ProjectDto AddProject(string name, string? description = null, IReadOnlyList<ProjectWidgetDto>? widgets = null, string? category = null)
    {
        var project = new ProjectDto(NextId(), name, description, Now, Now, widgets ?? [], category) { Workflows = [new ProjectWorkflowDto(Core.Model.WorkflowDocument.MainId, "Main")] };
        Projects.Add(project);
        return project;
    }

    /// <summary>A page of projects as the server would answer it.</summary>
    /// <param name="items">The projects on the page.</param>
    /// <param name="total">The number of matches on all pages; the item count when not given.</param>
    /// <returns>The first page, of 6.</returns>
    public static ProjectPageDto PageOf(IReadOnlyList<ProjectDto> items, int? total = null) => new(items, total ?? items.Count, 1, 6);

    /// <summary>Adds a document store as if the server had stored it.</summary>
    /// <param name="name">The store's name.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>The store.</returns>
    public DocumentStoreDto AddDocumentStore(string name, DocumentStoreKind kind = DocumentStoreKind.Local, string folder = "")
    {
        var store = ToStore(NextId(), new DocumentStoreInputDto(name, null, kind, kind == DocumentStoreKind.Local ? "Documents" : kind == DocumentStoreKind.Network ? "Team share" : null, folder, false, false, null), null);
        DocumentStores.Add(store);
        return store;
    }

    /// <summary>Adds an API key as if the server had stored it.</summary>
    /// <param name="name">The key's name.</param>
    /// <param name="description">The optional description.</param>
    /// <returns>The key, without its value.</returns>
    public ApiKeyDto AddApiKey(string name, string? description = null)
    {
        var key = new ApiKeyDto(NextId(), name, description, Now, Now, Now);
        ApiKeys.Add(key);
        return key;
    }

    /// <summary>Adds a variable.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">A static variable's value, or <see langword="null"/> for a runtime variable.</param>
    /// <returns>The variable.</returns>
    public VariableDto AddVariable(string name, string? value = null)
    {
        var variable = ToVariable(NextId(), new VariableInputDto(name, value is null ? VariableKind.Runtime : VariableKind.Static, value));
        Variables.Add(variable);
        return variable;
    }

    /// <summary>Adds a file to a project.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="fileName">The file name.</param>
    /// <param name="length">The size in bytes.</param>
    /// <returns>The file.</returns>
    public StoredFileDto AddFile(Guid projectId, string fileName, long length)
    {
        var file = new StoredFileDto(NextId(), fileName, length, Now);
        FilesOf(projectId).Add(file);
        return file;
    }

    /// <inheritdoc />
    /// <remarks>Pages like the server: past the end, it serves the last page.</remarks>
    public Task<ProjectPageDto> GetProjectsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetProjects {search}|{page}|{pageSize}", cancellationToken);
        if (ProjectsAnswer is not null)
        {
            return ProjectsAnswer(search, cancellationToken);
        }

        // Like the server: the name, the description or the category contains the text.
        var matches = Projects
            .Where(project => string.IsNullOrWhiteSpace(search)
                || new[] { project.Name, project.Description, project.Category }.Any(text => text?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
        var served = Math.Min(page, Math.Max(1, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new ProjectPageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    public Task<ProjectDto> GetProjectAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetProject {id}", cancellationToken);
        return Task.FromResult(Projects.FirstOrDefault(project => project.Id == id) ?? throw NotFound());
    }

    /// <inheritdoc />
    public Task<ProjectDto> CreateProjectAsync(ProjectInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateProject {input.Name}|{input.Description}|{input.Category}", cancellationToken);
        return Task.FromResult(AddProject(input.Name, input.Description, category: input.Category));
    }

    /// <inheritdoc />
    public Task<ProjectDto> UpdateProjectAsync(Guid id, ProjectInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateProject {input.Name}|{input.Description}|{input.Category}", cancellationToken);
        var index = Projects.FindIndex(project => project.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        Projects[index] = Projects[index] with { Name = input.Name, Description = input.Description, Category = input.Category };
        return Task.FromResult(Projects[index]);
    }

    /// <inheritdoc />
    public async Task DeleteProjectAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteProject {id}", cancellationToken);
        await DeleteProjectHold;
        Projects.RemoveAll(project => project.Id == id);
    }

    /// <inheritdoc />
    /// <remarks>Pages like the server: past the end, it serves the last page.</remarks>
    public Task<VariablePageDto> GetVariablesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetVariables {search}|{page}|{pageSize}", cancellationToken);
        var matches = Variables
            .Where(variable => string.IsNullOrWhiteSpace(search)
                || variable.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || variable.Value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        var served = Math.Min(page, Math.Max(1, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new VariablePageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    /// <remarks>Refuses a name in use, ignoring case, with the server's field problem.</remarks>
    public Task<VariableDto> CreateVariableAsync(VariableInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateVariable {input.Name}|{input.Kind}|{input.Value}", cancellationToken);
        CheckName(input.Name, null);
        var variable = ToVariable(NextId(), input);
        Variables.Add(variable);
        return Task.FromResult(variable);
    }

    /// <inheritdoc />
    public Task<VariableDto> UpdateVariableAsync(Guid id, VariableInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateVariable {input.Name}|{input.Kind}|{input.Value}", cancellationToken);
        var index = Variables.FindIndex(variable => variable.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        CheckName(input.Name, id);
        Variables[index] = ToVariable(id, input);
        return Task.FromResult(Variables[index]);
    }

    /// <inheritdoc />
    public Task DeleteVariableAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteVariable {id}", cancellationToken);
        Variables.RemoveAll(variable => variable.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<UsageDto> GetVariableUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetVariableUsage {id}", cancellationToken);
        return Task.FromResult(new UsageDto(VariableUsage.TryGetValue(id, out var projects) ? projects : []));
    }

    /// <inheritdoc />
    public Task<ApiKeyPageDto> GetApiKeysAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetApiKeys {search}|{page}|{pageSize}", cancellationToken);
        var matches = ApiKeys
            .Where(key => string.IsNullOrWhiteSpace(search)
                || key.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || key.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        var served = Math.Min(page, Math.Max(1, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new ApiKeyPageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    /// <remarks>Refuses a name in use, ignoring case, with the server's field problem. The call record keeps the value, so tests can check what was sent.</remarks>
    public Task<ApiKeyDto> CreateApiKeyAsync(ApiKeyCreateDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateApiKey {input.Name}|{input.Description}|{input.Value}", cancellationToken);
        if (ApiKeys.Any(key => string.Equals(key.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException("The API key has problems.", 400, new Dictionary<string, string[]> { ["name"] = [$"An API key named \"{input.Name}\" already exists."] });
        }

        return Task.FromResult(AddApiKey(input.Name, input.Description));
    }

    /// <inheritdoc />
    public Task<ApiKeyDto> UpdateApiKeyAsync(Guid id, ApiKeyUpdateDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateApiKey {id}|{input.Description}|{input.Value ?? "(keep)"}", cancellationToken);
        var index = ApiKeys.FindIndex(key => key.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        ApiKeys[index] = ApiKeys[index] with { Description = input.Description };
        return Task.FromResult(ApiKeys[index]);
    }

    /// <inheritdoc />
    public Task DeleteApiKeyAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteApiKey {id}", cancellationToken);
        ApiKeys.RemoveAll(key => key.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<UsageDto> GetApiKeyUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetApiKeyUsage {id}", cancellationToken);
        return Task.FromResult(new UsageDto(ApiKeyUsage.TryGetValue(id, out var projects) ? projects : [], ApiKeyAssistants.TryGetValue(id, out var assistants) ? assistants : []));
    }

    /// <inheritdoc />
    public Task<DocumentStoreSetupDto> GetDocumentStoreSetupAsync(CancellationToken cancellationToken)
    {
        Record("GetDocumentStoreSetup", cancellationToken);
        return Task.FromResult(DocumentStoreSetup);
    }

    /// <inheritdoc />
    public Task<DocumentStorePageDto> GetDocumentStoresAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        Record($"GetDocumentStores {search}|{page}|{pageSize}", cancellationToken);
        var matches = DocumentStores
            .Where(store => string.IsNullOrWhiteSpace(search)
                || store.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || store.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) == true
                || store.Folder.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var served = Math.Min(page, Math.Max(1, (matches.Count + pageSize - 1) / pageSize));
        return Task.FromResult(new DocumentStorePageDto([.. matches.Skip((served - 1) * pageSize).Take(pageSize)], matches.Count, served, pageSize));
    }

    /// <inheritdoc />
    /// <remarks>Refuses a name in use, ignoring case, with the server's field problem.</remarks>
    public Task<DocumentStoreDto> CreateDocumentStoreAsync(DocumentStoreInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateDocumentStore {Describe(input)}", cancellationToken);
        CheckStoreName(input.Name, null);
        var store = ToStore(NextId(), input, null);
        DocumentStores.Add(store);
        return Task.FromResult(store);
    }

    /// <inheritdoc />
    public Task<DocumentStoreDto> UpdateDocumentStoreAsync(Guid id, DocumentStoreInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateDocumentStore {id}|{Describe(input)}", cancellationToken);
        var index = DocumentStores.FindIndex(store => store.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        CheckStoreName(input.Name, id);
        DocumentStores[index] = ToStore(id, input, DocumentStores[index]);
        return Task.FromResult(DocumentStores[index]);
    }

    /// <inheritdoc />
    public Task DeleteDocumentStoreAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteDocumentStore {id}", cancellationToken);
        DocumentStores.RemoveAll(store => store.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<UsageDto> GetDocumentStoreUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetDocumentStoreUsage {id}", cancellationToken);
        return Task.FromResult(new UsageDto(DocumentStoreUsage.TryGetValue(id, out var projects) ? projects : []));
    }

    /// <inheritdoc />
    public Task<StoreBrowseDto> BrowseDocumentStoreAsync(Guid id, string? path, CancellationToken cancellationToken)
    {
        Record($"BrowseDocumentStore {id}|{path}", cancellationToken);
        var folder = path ?? string.Empty;
        return Task.FromResult(new StoreBrowseDto(folder, StoreFolders.TryGetValue((id, folder), out var entries) ? entries : []));
    }

    /// <inheritdoc />
    public Task<StoreTestDto> TestDocumentStoreAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"TestDocumentStore {id}", cancellationToken);
        return Task.FromResult(StoreTest);
    }

    /// <inheritdoc />
    public Task<SearchIndexDto> GetSearchIndexAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetSearchIndex {id}", cancellationToken);
        return Task.FromResult(SearchIndex);
    }

    /// <inheritdoc />
    public Task<SearchIndexDto> SetSearchIndexAsync(Guid id, SearchIndexInputDto input, CancellationToken cancellationToken)
    {
        Record($"SetSearchIndex {id} {input.Credential} {input.Model}", cancellationToken);
        SearchIndex = new SearchIndexDto(input.Credential, input.Model, null, 0, 0);
        return Task.FromResult(SearchIndex);
    }

    /// <inheritdoc />
    public Task RemoveSearchIndexAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"RemoveSearchIndex {id}", cancellationToken);
        SearchIndex = new SearchIndexDto(null, null, null, 0, 0);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IndexBuildDto> BuildSearchIndexAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"BuildSearchIndex {id}", cancellationToken);
        SearchIndex = SearchIndex with { IndexedAt = Now, Files = 3, Chunks = 12 };
        return Task.FromResult(new IndexBuildDto(3 + BuildProblems.Count, 3, 0, 0, SearchIndex, BuildProblems, 1.5));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<StoredFileDto>> GetFilesAsync(Guid projectId, CancellationToken cancellationToken)
    {
        Record($"GetFiles {projectId}", cancellationToken);
        return Task.FromResult<IReadOnlyList<StoredFileDto>>([.. FilesOf(projectId)]);
    }

    /// <inheritdoc />
    public async Task<StoredFileDto> UploadFileAsync(Guid projectId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        Record($"UploadFile {fileName}", cancellationToken);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        Uploads.Add((projectId, fileName, buffer.ToArray()));
        return AddFile(projectId, fileName, buffer.Length);
    }

    /// <inheritdoc />
    public Task DeleteFileAsync(Guid projectId, Guid fileId, CancellationToken cancellationToken)
    {
        Record($"DeleteFile {fileId}", cancellationToken);
        FilesOf(projectId).RemoveAll(file => file.Id == fileId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CredentialKindDto>> GetCredentialKindsAsync(CancellationToken cancellationToken)
    {
        Record("GetCredentialKinds", cancellationToken);
        return Task.FromResult<IReadOnlyList<CredentialKindDto>>([.. Kinds]);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CredentialDto>> GetCredentialsAsync(CancellationToken cancellationToken)
    {
        Record("GetCredentials", cancellationToken);
        return Task.FromResult<IReadOnlyList<CredentialDto>>([.. Credentials]);
    }

    /// <inheritdoc />
    public Task<CredentialDto> CreateCredentialAsync(CredentialInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"CreateCredential {input.Name}", cancellationToken);
        SavedCredentials.Add(input);
        var credential = ToCredential(NextId(), input, hadSecret: false);
        Credentials.Add(credential);
        return Task.FromResult(credential);
    }

    /// <inheritdoc />
    public Task<CredentialDto> UpdateCredentialAsync(Guid id, CredentialInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"UpdateCredential {input.Name}", cancellationToken);
        SavedCredentials.Add(input);
        var index = Credentials.FindIndex(credential => credential.Id == id);
        if (index < 0)
        {
            throw NotFound();
        }

        Credentials[index] = ToCredential(id, input, Credentials[index].HasSecret);
        return Task.FromResult(Credentials[index]);
    }

    /// <inheritdoc />
    public Task DeleteCredentialAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteCredential {id}", cancellationToken);
        Credentials.RemoveAll(credential => credential.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<CredentialTestDto> TestCredentialAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"TestCredential {id}", cancellationToken);
        return Task.FromResult(TestResults.GetValueOrDefault(id) ?? new CredentialTestDto(true, "It works.", null));
    }

    /// <inheritdoc />
    public Task<LimitsDto> GetLimitsAsync(CancellationToken cancellationToken)
    {
        Record("GetLimits", cancellationToken);
        return Task.FromResult(Limits);
    }

    /// <inheritdoc />
    public Task<PreferencesDto> SavePreferencesAsync(PreferencesChangeDto change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        Record($"SavePreferences {change.Theme}|{change.ProjectView}", cancellationToken);
        SavedPreferences.Add(change);
        return Task.FromResult(change.ApplyTo(PreferencesDto.Default));
    }

    /// <inheritdoc />
    public Task<AccountDto> GetAccountAsync(CancellationToken cancellationToken)
    {
        Record("GetAccount", cancellationToken);
        return Task.FromResult(Account);
    }

    /// <inheritdoc />
    public Task<AccountDto> SaveProfileAsync(ProfileInputDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"SaveProfile {input.FullName}|{input.PhoneNumber}|{input.DateOfBirth:yyyy-MM-dd}", cancellationToken);
        Account = Account with { FullName = input.FullName, PhoneNumber = input.PhoneNumber, DateOfBirth = input.DateOfBirth };
        return Task.FromResult(Account);
    }

    /// <inheritdoc />
    public Task SendEmailCodeAsync(EmailCodeRequestDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"SendEmailCode {input.Email}|{input.CurrentPassword}", cancellationToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<AccountDto> ChangeEmailAsync(EmailChangeDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ChangeEmail {input.Email}|{input.Code}", cancellationToken);
        Account = Account with { Email = input.Email, EmailConfirmed = true };
        return Task.FromResult(Account);
    }

    /// <inheritdoc />
    public Task<AccountDto> SetEmailAsync(EmailSetDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"SetEmail {input.Email}|{input.CurrentPassword}", cancellationToken);
        Account = Account with { Email = input.Email, EmailConfirmed = false };
        return Task.FromResult(Account);
    }

    /// <inheritdoc />
    public Task<AccountDto> ChangeUserNameAsync(UserNameChangeDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ChangeUserName {input.UserName}|{input.CurrentPassword}", cancellationToken);
        Account = Account with { UserName = input.UserName, HasUserName = true };
        return Task.FromResult(Account);
    }

    /// <inheritdoc />
    public Task ChangePasswordAsync(PasswordChangeDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ChangePassword {input.CurrentPassword}|{input.NewPassword}", cancellationToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SendPasswordCodeAsync(CancellationToken cancellationToken)
    {
        Record("SendPasswordCode", cancellationToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ResetPasswordAsync(PasswordResetDto input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        Record($"ResetPassword {input.Code}|{input.NewPassword}", cancellationToken);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        Record("SignOut", cancellationToken);
        return Task.CompletedTask;
    }

    private static ApiException NotFound() => new("Not Found", 404);

    private static VariableDto ToVariable(Guid id, VariableInputDto input) => new(
        id,
        input.Name,
        input.Kind,
        input.Kind == VariableKind.Static ? input.Value ?? string.Empty : null,
        input.Kind == VariableKind.Static ? global::NeuRail.Core.Variables.VariableTypes.Infer(input.Value ?? string.Empty) : null,
        Now,
        Now);

    private static string Describe(DocumentStoreInputDto input) =>
        $"{input.Name}|{input.Description}|{input.Kind}|{input.Root}|{input.Folder}|{input.IncludeSubfolders}|{input.CanAdd}|{string.Join(",", input.FileTypes ?? [])}";

    private static DocumentStoreDto ToStore(Guid id, DocumentStoreInputDto input, DocumentStoreDto? old) => new(
        id,
        input.Name,
        input.Description,
        input.Kind,
        input.Root,
        input.Folder ?? string.Empty,
        input.IncludeSubfolders,
        input.CanAdd,
        input.FileTypes is { Count: > 0 } types ? types : [".md", ".txt"],
        input.Kind == DocumentStoreKind.OneDrive ? old?.Connected ?? false : null,
        old?.Account,
        old?.CreatedAt ?? Now,
        Now);

    private void CheckStoreName(string name, Guid? id)
    {
        if (DocumentStores.Any(store => store.Id != id && string.Equals(store.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException("The document store has problems.", 400, new Dictionary<string, string[]> { ["name"] = [$"A document store named \"{name}\" already exists."] });
        }
    }

    private void CheckName(string name, Guid? id)
    {
        if (Variables.Any(variable => variable.Id != id && string.Equals(variable.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException("The variable has problems.", 400, new Dictionary<string, string[]> { ["name"] = [$"A variable named \"{name}\" already exists."] });
        }
    }

    private static CredentialDto ToCredential(Guid id, CredentialInputDto input, bool hadSecret) => new(
        id,
        input.Name,
        input.Kind,
        input.Settings.Where(setting => setting.Value is not null).ToDictionary(setting => setting.Key, setting => setting.Value!),
        hadSecret || input.Secrets.Count > 0,
        input.Kind != "openai-compatible",
        Now);

    private List<StoredFileDto> FilesOf(Guid projectId)
    {
        if (!Files.TryGetValue(projectId, out var files))
        {
            files = [];
            Files[projectId] = files;
        }

        return files;
    }

    private void Record(string call, CancellationToken cancellationToken, [CallerMemberName] string method = "")
    {
        Calls.Add(call);
        Tokens.Add(cancellationToken);
        if (_failures.TryGetValue(method, out var exception))
        {
            throw exception;
        }
    }

    /// <summary>The tools <see cref="GetToolsAsync"/> returns.</summary>
    public List<ToolDto> Tools { get; } = [];

    /// <summary>What <see cref="GetToolsStatusAsync"/> returns.</summary>
    public ToolsStatusDto ToolsStatus { get; set; } = new(true, true, false, true, "3.12.6", null);

    /// <summary>The tools <see cref="GetPendingToolsAsync"/> returns.</summary>
    public List<ToolDto> PendingTools { get; } = [];

    /// <summary>What <see cref="TestToolAsync"/> returns.</summary>
    public ToolTestResultDto ToolTestResult { get; set; } = new(true, new Dictionary<string, string> { ["result"] = "3" }, null, null);

    /// <summary>What <see cref="GetEnvironmentAsync"/> returns.</summary>
    public EnvironmentDto? Environment { get; set; }

    public Task<StoreEntryDto> UploadStoreFileAsync(Guid id, string? folder, string fileName, Stream content, CancellationToken cancellationToken)
    {
        Record($"UploadStoreFile {id} {folder} {fileName}", cancellationToken);
        return Task.FromResult(new StoreEntryDto(fileName, string.IsNullOrEmpty(folder) ? fileName : $"{folder}/{fileName}", false, content.Length, null));
    }

    public Task DeleteStoreFileAsync(Guid id, string path, CancellationToken cancellationToken)
    {
        Record($"DeleteStoreFile {id} {path}", cancellationToken);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ToolDto>> GetToolsAsync(CancellationToken cancellationToken)
    {
        Record("GetTools", cancellationToken);
        return Task.FromResult<IReadOnlyList<ToolDto>>([.. Tools]);
    }

    public Task<ToolsStatusDto> GetToolsStatusAsync(CancellationToken cancellationToken)
    {
        Record("GetToolsStatus", cancellationToken);
        return Task.FromResult(ToolsStatus);
    }

    public Task<ToolDto> CreateToolAsync(ToolInputDto input, CancellationToken cancellationToken)
    {
        Record($"CreateTool {input.Name}", cancellationToken);
        var tool = ToolOf(Guid.NewGuid(), input);
        Tools.Add(tool);
        return Task.FromResult(tool);
    }

    public Task<ToolDto> UpdateToolAsync(Guid id, ToolInputDto input, CancellationToken cancellationToken)
    {
        Record($"UpdateTool {id}", cancellationToken);
        var tool = ToolOf(id, input);
        Tools.RemoveAll(existing => existing.Id == id);
        Tools.Add(tool);
        return Task.FromResult(tool);
    }

    public Task DeleteToolAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteTool {id}", cancellationToken);
        Tools.RemoveAll(tool => tool.Id == id);
        return Task.CompletedTask;
    }

    public Task<UsageDto> GetToolUsageAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetToolUsage {id}", cancellationToken);
        return Task.FromResult(new UsageDto([]));
    }

    public Task<ToolTestResultDto> TestToolAsync(Guid id, ToolTestDto input, CancellationToken cancellationToken)
    {
        Record($"TestTool {id}", cancellationToken);
        return Task.FromResult(ToolTestResult);
    }

    public Task<IReadOnlyList<ToolDto>> GetPendingToolsAsync(Guid projectId, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        Record($"GetPendingTools {projectId} {string.Join(",", names)}", cancellationToken);
        return Task.FromResult<IReadOnlyList<ToolDto>>([.. PendingTools]);
    }

    public Task ConfirmToolsAsync(Guid projectId, IReadOnlyList<ToolConfirmationItemDto> tools, CancellationToken cancellationToken)
    {
        Record($"ConfirmTools {projectId} {string.Join(",", tools.Select(tool => tool.ToolId))}", cancellationToken);
        PendingTools.Clear();
        return Task.CompletedTask;
    }

    public Task<EnvironmentDto> GetEnvironmentAsync(bool refresh, CancellationToken cancellationToken)
    {
        Record($"GetEnvironment {refresh}", cancellationToken);
        return Environment is null ? throw new ApiException("Forbidden", 403) : Task.FromResult(Environment);
    }

    private static ToolDto ToolOf(Guid id, ToolInputDto input) => new(
        id, input.Name, input.Description, input.Language, input.Script, input.Inputs ?? [], input.Outputs ?? [],
        input.Environment ?? new Dictionary<string, string>(), input.TimeoutSeconds, input.AllowNetwork, "HASH", DateTime.UnixEpoch, DateTime.UnixEpoch, input.OnlyReads);
}
