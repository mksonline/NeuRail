using NeuRail.Core.Runs;

namespace NeuRail.Web.Client.Api;

/// <summary>The server API the pages use (<c>/api/v1</c>). Failures throw <see cref="ApiException"/>.</summary>
public interface INeuRailApi
{
    /// <summary>Lists a page of projects, most recently changed first.</summary>
    /// <param name="search">Only projects whose name contains this text, if given.</param>
    /// <param name="page">The page, counted from 1; past the end, the server serves the last page.</param>
    /// <param name="pageSize">Projects per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page, with the total number of matching projects.</returns>
    Task<ProjectPageDto> GetProjectsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Gets a project.</summary>
    /// <param name="id">The project id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The project.</returns>
    Task<ProjectDto> GetProjectAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Creates a project with an empty <c>main</c> workflow.</summary>
    /// <param name="input">Its name and description.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new project.</returns>
    Task<ProjectDto> CreateProjectAsync(ProjectInputDto input, CancellationToken cancellationToken);

    /// <summary>Renames a project or changes its description.</summary>
    /// <param name="id">The project id.</param>
    /// <param name="input">The new name and description.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed project.</returns>
    Task<ProjectDto> UpdateProjectAsync(Guid id, ProjectInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes a project with its workflows and files.</summary>
    /// <param name="id">The project id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteProjectAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Lists the workspace's variables a page at a time, by name.</summary>
    /// <param name="search">Text the name or the value contains, or <see langword="null"/> for every variable.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="pageSize">Variables per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page: the last one when <paramref name="page"/> is past the end.</returns>
    Task<VariablePageDto> GetVariablesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Creates a variable.</summary>
    /// <param name="input">The name, kind and value.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new variable.</returns>
    Task<VariableDto> CreateVariableAsync(VariableInputDto input, CancellationToken cancellationToken);

    /// <summary>Changes a variable's name, kind or value.</summary>
    /// <param name="id">The variable id.</param>
    /// <param name="input">The new name, kind and value.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed variable.</returns>
    Task<VariableDto> UpdateVariableAsync(Guid id, VariableInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes a variable.</summary>
    /// <param name="id">The variable id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteVariableAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the projects whose saved workflows refer to a variable.</summary>
    /// <param name="id">The variable id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The projects' names.</returns>
    Task<UsageDto> GetVariableUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Lists the workspace's API keys a page at a time, by name, never with their values.</summary>
    /// <param name="search">Text the name or the description contains, or <see langword="null"/> for every key.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="pageSize">Keys per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page: the last one when <paramref name="page"/> is past the end.</returns>
    Task<ApiKeyPageDto> GetApiKeysAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Creates an API key; the server encrypts the value and never sends it back.</summary>
    /// <param name="input">The name, description and value.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The created key, without its value.</returns>
    Task<ApiKeyDto> CreateApiKeyAsync(ApiKeyCreateDto input, CancellationToken cancellationToken);

    /// <summary>Changes an API key's description, and replaces its value when a new one is given.</summary>
    /// <param name="id">The key id.</param>
    /// <param name="input">The description, and the new value or none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed key, without its value.</returns>
    Task<ApiKeyDto> UpdateApiKeyAsync(Guid id, ApiKeyUpdateDto input, CancellationToken cancellationToken);

    /// <summary>Deletes an API key.</summary>
    /// <param name="id">The key id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteApiKeyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the projects whose saved workflows refer to an API key.</summary>
    /// <param name="id">The key id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The projects' names.</returns>
    Task<UsageDto> GetApiKeyUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Lists the workspace's assistants a page at a time, by name (R1.36).</summary>
    /// <param name="search">Text the name, description, model, credential or role contains, or <see langword="null"/> for every assistant.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="pageSize">Assistants per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page: the last one when <paramref name="page"/> is past the end.</returns>
    Task<AssistantPageDto> GetAssistantsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Creates an assistant.</summary>
    /// <param name="input">The assistant.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The created assistant.</returns>
    Task<AssistantDto> CreateAssistantAsync(AssistantInputDto input, CancellationToken cancellationToken);

    /// <summary>Changes an assistant.</summary>
    /// <param name="id">The assistant id.</param>
    /// <param name="input">The assistant.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed assistant.</returns>
    Task<AssistantDto> UpdateAssistantAsync(Guid id, AssistantInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes an assistant.</summary>
    /// <param name="id">The assistant id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteAssistantAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the projects that pick an assistant in a widget or as their default.</summary>
    /// <param name="id">The assistant id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The projects' names.</returns>
    Task<UsageDto> GetAssistantUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Sends a short prompt through an assistant and returns its reply.</summary>
    /// <param name="id">The assistant id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Whether it answered, and the reply.</returns>
    Task<AssistantTestDto> TestAssistantAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Asks a provider which models it offers, for an assistant as its form holds it.</summary>
    /// <param name="input">The provider, where it is and the name of its credential.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The models, or why they couldn't be listed.</returns>
    Task<AssistantModelsDto> ListAssistantModelsAsync(AssistantModelsInputDto input, CancellationToken cancellationToken);

    /// <summary>The categories the workspace's projects use, for suggestions.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The categories, sorted.</returns>
    Task<IReadOnlyList<string>> GetProjectCategoriesAsync(CancellationToken cancellationToken);

    /// <summary>Saves a project's Configuration (R1.24).</summary>
    /// <param name="id">The project id.</param>
    /// <param name="configuration">The Configuration.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed project.</returns>
    Task<ProjectDto> ConfigureProjectAsync(Guid id, NeuRail.Core.Model.ProjectConfiguration configuration, CancellationToken cancellationToken);

    /// <summary>What the server offers for document stores: its roots, OneDrive and the limits.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The setup.</returns>
    Task<DocumentStoreSetupDto> GetDocumentStoreSetupAsync(CancellationToken cancellationToken);

    /// <summary>Lists the workspace's document stores a page at a time, by name.</summary>
    /// <param name="search">Text the name, description or location contains, or <see langword="null"/> for every store.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="pageSize">Stores per page, 1 to 100.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page: the last one when <paramref name="page"/> is past the end.</returns>
    Task<DocumentStorePageDto> GetDocumentStoresAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Creates a document store.</summary>
    /// <param name="input">Its settings.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The created store.</returns>
    Task<DocumentStoreDto> CreateDocumentStoreAsync(DocumentStoreInputDto input, CancellationToken cancellationToken);

    /// <summary>Changes a document store's settings; its kind stays.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="input">The new settings.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The changed store.</returns>
    Task<DocumentStoreDto> UpdateDocumentStoreAsync(Guid id, DocumentStoreInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes a document store; its files stay where they are.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteDocumentStoreAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Finds the projects whose saved workflows refer to a document store.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The projects' names.</returns>
    Task<UsageDto> GetDocumentStoreUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Lists a folder of a store.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="path">The folder inside the store; empty for its own folder.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The folder's entries.</returns>
    Task<StoreBrowseDto> BrowseDocumentStoreAsync(Guid id, string? path, CancellationToken cancellationToken);

    /// <summary>Checks that a store works as set up.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the check found.</returns>
    Task<StoreTestDto> TestDocumentStoreAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Reads a store's search index (R2.1).</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The index's settings and size.</returns>
    Task<SearchIndexDto> GetSearchIndexAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Sets a store's search index model; a new model removes the old passages.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="input">The connection and model.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The index.</returns>
    Task<SearchIndexDto> SetSearchIndexAsync(Guid id, SearchIndexInputDto input, CancellationToken cancellationToken);

    /// <summary>Removes a store's search index.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is removed.</returns>
    Task RemoveSearchIndexAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Builds or refreshes a store's search index.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What the build did.</returns>
    Task<IndexBuildDto> BuildSearchIndexAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Uploads a file to an uploaded-files store.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="folder">The folder inside the store; empty for its top folder.</param>
    /// <param name="fileName">The file name.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new entry.</returns>
    Task<StoreEntryDto> UploadStoreFileAsync(Guid id, string? folder, string fileName, Stream content, CancellationToken cancellationToken);

    /// <summary>Deletes a file from an uploaded-files store.</summary>
    /// <param name="id">The store id.</param>
    /// <param name="path">The file's path inside the store.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteStoreFileAsync(Guid id, string path, CancellationToken cancellationToken);

    /// <summary>Lists the workspace's tools, by name.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The tools, scripts included.</returns>
    Task<IReadOnlyList<ToolDto>> GetToolsAsync(CancellationToken cancellationToken);

    /// <summary>Says whether tools can run on this server and whether the caller manages them.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ToolsStatusDto> GetToolsStatusAsync(CancellationToken cancellationToken);

    /// <summary>Adds a tool (administrator only).</summary>
    /// <param name="input">The tool.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The saved tool.</returns>
    Task<ToolDto> CreateToolAsync(ToolInputDto input, CancellationToken cancellationToken);

    /// <summary>Changes a tool (administrator only); its name stays.</summary>
    /// <param name="id">The tool id.</param>
    /// <param name="input">The tool.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The saved tool.</returns>
    Task<ToolDto> UpdateToolAsync(Guid id, ToolInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes a tool (administrator only).</summary>
    /// <param name="id">The tool id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteToolAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The projects whose saved workflows run a tool.</summary>
    /// <param name="id">The tool id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The projects.</returns>
    Task<UsageDto> GetToolUsageAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Runs a saved tool with sample input (administrator only).</summary>
    /// <param name="id">The tool id.</param>
    /// <param name="input">The sample input.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>How it ended.</returns>
    Task<ToolTestResultDto> TestToolAsync(Guid id, ToolTestDto input, CancellationToken cancellationToken);

    /// <summary>The tools named that a project hasn't confirmed as they are now.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="names">The tool names.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The tools to confirm, scripts included.</returns>
    Task<IReadOnlyList<ToolDto>> GetPendingToolsAsync(Guid projectId, IReadOnlyList<string> names, CancellationToken cancellationToken);

    /// <summary>Confirms tools for a project, as the user read them.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="tools">Each tool with the hash the user read.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when they are confirmed.</returns>
    Task ConfirmToolsAsync(Guid projectId, IReadOnlyList<ToolConfirmationItemDto> tools, CancellationToken cancellationToken);

    /// <summary>The Environment page (administrator only).</summary>
    /// <param name="refresh">Whether to detect again instead of using the last detection.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The components and their status.</returns>
    Task<EnvironmentDto> GetEnvironmentAsync(bool refresh, CancellationToken cancellationToken);

    /// <summary>Lists a project's files, newest first.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The files.</returns>
    Task<IReadOnlyList<StoredFileDto>> GetFilesAsync(Guid projectId, CancellationToken cancellationToken);

    /// <summary>Uploads a file to a project.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="fileName">The file name.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The stored file.</returns>
    Task<StoredFileDto> UploadFileAsync(Guid projectId, string fileName, Stream content, CancellationToken cancellationToken);

    /// <summary>Deletes a project's file.</summary>
    /// <param name="projectId">The project id.</param>
    /// <param name="fileId">The file id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteFileAsync(Guid projectId, Guid fileId, CancellationToken cancellationToken);

    /// <summary>Lists the credential kinds and their form fields.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The kinds.</returns>
    Task<IReadOnlyList<CredentialKindDto>> GetCredentialKindsAsync(CancellationToken cancellationToken);

    /// <summary>Lists the credentials by name.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The credentials, without secrets.</returns>
    Task<IReadOnlyList<CredentialDto>> GetCredentialsAsync(CancellationToken cancellationToken);

    /// <summary>Creates a credential.</summary>
    /// <param name="input">What the user entered.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The saved credential.</returns>
    Task<CredentialDto> CreateCredentialAsync(CredentialInputDto input, CancellationToken cancellationToken);

    /// <summary>Changes a credential.</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="input">What the user entered.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The saved credential.</returns>
    Task<CredentialDto> UpdateCredentialAsync(Guid id, CredentialInputDto input, CancellationToken cancellationToken);

    /// <summary>Deletes a credential.</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it is gone.</returns>
    Task DeleteCredentialAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Checks that a credential's server answers.</summary>
    /// <param name="id">The credential id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The outcome.</returns>
    Task<CredentialTestDto> TestCredentialAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Gets the server's limits that the browser checks before sending something, such as uploads.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The limits.</returns>
    Task<LimitsDto> GetLimitsAsync(CancellationToken cancellationToken);

    /// <summary>Changes some of the signed-in user's preferences; the server keeps the others as stored.</summary>
    /// <param name="change">The values to change.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The preferences as stored after the change.</returns>
    Task<PreferencesDto> SavePreferencesAsync(PreferencesChangeDto change, CancellationToken cancellationToken);

    /// <summary>Gets the workspace's artifact storage by project, widget and kind (Settings → Storage, DEC-092).</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The usage.</returns>
    Task<StorageUsageDto> GetStorageAsync(CancellationToken cancellationToken);

    /// <summary><i>Clear cache</i> for a project (DEC-092): its renders, or all its artifacts, go to the trash.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="rendersOnly">Only renders, or everything.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>What was cleared.</returns>
    Task<ArtifactsClearedDto> ClearArtifactsAsync(Guid projectId, bool rendersOnly, CancellationToken cancellationToken);

    /// <summary>Lists the signed-in user's remembered chats (R2.7), the most recent first.</summary>
    /// <param name="projectId">Only this project's chats; <see langword="null"/> for all.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The chats.</returns>
    Task<IReadOnlyList<ConversationSummaryDto>> GetConversationsAsync(Guid? projectId, CancellationToken cancellationToken);

    /// <summary>Gets a remembered chat with its turns.</summary>
    /// <param name="id">The conversation id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The chat.</returns>
    Task<ConversationDto> GetConversationAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes a remembered chat.</summary>
    /// <param name="id">The conversation id.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when it's deleted.</returns>
    Task DeleteConversationAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes all the signed-in user's remembered chats.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when they're deleted.</returns>
    Task DeleteConversationsAsync(CancellationToken cancellationToken);

    /// <summary>Gets the signed-in user's account, for the Security and Profile pages (Q17).</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The account.</returns>
    Task<AccountDto> GetAccountAsync(CancellationToken cancellationToken);

    /// <summary>Saves the full name, phone and date of birth.</summary>
    /// <param name="input">The profile.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The account after the change.</returns>
    Task<AccountDto> SaveProfileAsync(ProfileInputDto input, CancellationToken cancellationToken);

    /// <summary>Sends a 6-digit code to confirm the current email, or to move to another one (which needs the password).</summary>
    /// <param name="input">The address and, to move, the current password.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the code was sent.</returns>
    Task SendEmailCodeAsync(EmailCodeRequestDto input, CancellationToken cancellationToken);

    /// <summary>Confirms the current email, or moves to the new one, with the code sent to that address.</summary>
    /// <param name="input">The address and the code.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The account after the change.</returns>
    Task<AccountDto> ChangeEmailAsync(EmailChangeDto input, CancellationToken cancellationToken);

    /// <summary>Moves to another email without a code, on a server that can't send email; it stays unconfirmed.</summary>
    /// <param name="input">The new address and the current password.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The account after the change.</returns>
    Task<AccountDto> SetEmailAsync(EmailSetDto input, CancellationToken cancellationToken);

    /// <summary>Changes the username.</summary>
    /// <param name="input">The new username and the current password.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The account after the change.</returns>
    Task<AccountDto> ChangeUserNameAsync(UserNameChangeDto input, CancellationToken cancellationToken);

    /// <summary>Changes the password, confirmed with the current one.</summary>
    /// <param name="input">The current and new passwords.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the password changed.</returns>
    Task ChangePasswordAsync(PasswordChangeDto input, CancellationToken cancellationToken);

    /// <summary>Sends a password code to the confirmed email.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the code was sent.</returns>
    Task SendPasswordCodeAsync(CancellationToken cancellationToken);

    /// <summary>Changes the password with a code sent to the confirmed email.</summary>
    /// <param name="input">The code and the new password.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the password changed.</returns>
    Task ResetPasswordAsync(PasswordResetDto input, CancellationToken cancellationToken);

    /// <summary>Signs this session out.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the session ended.</returns>
    Task SignOutAsync(CancellationToken cancellationToken);

    /// <summary>Lists stored runs, newest first (Executions, R1.41).</summary>
    /// <param name="projectId">Only this project's runs, or all.</param>
    /// <param name="workflowId">Only this workflow's runs, or all.</param>
    /// <param name="status">Only runs that ended this way, or all.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="pageSize">The runs per page.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The page.</returns>
    Task<RunPageDto> GetRunsAsync(Guid? projectId, string? workflowId, RunStatus? status, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Gets a stored run with its events.</summary>
    /// <param name="id">The run.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The run.</returns>
    Task<RunDetailDto> GetRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes a stored run.</summary>
    /// <param name="id">The run.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the run is deleted.</returns>
    Task DeleteRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Deletes every stored run that started before a time.</summary>
    /// <param name="before">The time (UTC).</param>
    /// <param name="projectId">Only this project's runs, or all.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>How many runs were deleted.</returns>
    Task<RunsDeletedDto> DeleteRunsBeforeAsync(DateTime before, Guid? projectId, CancellationToken cancellationToken);

    /// <summary>Lists the Marketplace's templates: the starters, then the workspace's own (R1.42).</summary>
    /// <param name="search">Text to find in the title, description or category, or none.</param>
    /// <param name="category">Only this category, or all.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The templates.</returns>
    Task<IReadOnlyList<TemplateDto>> GetTemplatesAsync(string? search, string? category, CancellationToken cancellationToken);

    /// <summary>Saves a project's saved workflows as a template of the workspace (Save as template).</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="input">The title, description and category.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The template.</returns>
    Task<TemplateDto> SaveTemplateAsync(Guid projectId, TemplateInputDto input, CancellationToken cancellationToken);

    /// <summary>Makes a new project from a template.</summary>
    /// <param name="id">The template.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The new project and anything to set in it.</returns>
    Task<ImportResultDto> UseTemplateAsync(string id, CancellationToken cancellationToken);

    /// <summary>Deletes one of the workspace's own templates.</summary>
    /// <param name="id">The template.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A task that completes when the template is deleted.</returns>
    Task DeleteTemplateAsync(Guid id, CancellationToken cancellationToken);
}
