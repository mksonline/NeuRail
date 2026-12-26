using System.Globalization;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// The <see cref="INeuRailApi"/> over HTTP. The sign-in cookie goes with every request; state-changing requests also
/// carry the antiforgery token Blazor gives the page, in the <see cref="AntiforgeryHeader"/> header.
/// </summary>
/// <param name="http">An HTTP client whose base address is the app's origin.</param>
/// <param name="antiforgery">Supplies the page's antiforgery token.</param>
public sealed partial class NeuRailApi(HttpClient http, AntiforgeryStateProvider antiforgery) : INeuRailApi, IEditorApi, IOntologyApi
{
    /// <summary>The header the server reads the antiforgery token from.</summary>
    public const string AntiforgeryHeader = "X-XSRF-TOKEN";

    private const string Root = "api/v1/";

    /// <inheritdoc />
    public Task<ProjectPageDto> GetProjectsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"projects?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<ProjectPageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProjectDto> GetProjectAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<ProjectDto>(HttpMethod.Get, $"projects/{id}", null, cancellationToken);

    /// <inheritdoc />
    public Task<ProjectDto> CreateProjectAsync(ProjectInputDto input, CancellationToken cancellationToken) =>
        SendAsync<ProjectDto>(HttpMethod.Post, "projects", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<ProjectDto> UpdateProjectAsync(Guid id, ProjectInputDto input, CancellationToken cancellationToken) =>
        SendAsync<ProjectDto>(HttpMethod.Put, $"projects/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteProjectAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"projects/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<VariablePageDto> GetVariablesAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"variables?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<VariablePageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<VariableDto> CreateVariableAsync(VariableInputDto input, CancellationToken cancellationToken) =>
        SendAsync<VariableDto>(HttpMethod.Post, "variables", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<VariableDto> UpdateVariableAsync(Guid id, VariableInputDto input, CancellationToken cancellationToken) =>
        SendAsync<VariableDto>(HttpMethod.Put, $"variables/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteVariableAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"variables/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<UsageDto> GetVariableUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<UsageDto>(HttpMethod.Get, $"variables/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<ApiKeyPageDto> GetApiKeysAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"api-keys?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<ApiKeyPageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ApiKeyDto> CreateApiKeyAsync(ApiKeyCreateDto input, CancellationToken cancellationToken) =>
        SendAsync<ApiKeyDto>(HttpMethod.Post, "api-keys", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<ApiKeyDto> UpdateApiKeyAsync(Guid id, ApiKeyUpdateDto input, CancellationToken cancellationToken) =>
        SendAsync<ApiKeyDto>(HttpMethod.Put, $"api-keys/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteApiKeyAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"api-keys/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<UsageDto> GetApiKeyUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<UsageDto>(HttpMethod.Get, $"api-keys/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<AssistantPageDto> GetAssistantsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"assistants?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<AssistantPageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<AssistantDto> CreateAssistantAsync(AssistantInputDto input, CancellationToken cancellationToken) =>
        SendAsync<AssistantDto>(HttpMethod.Post, "assistants", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<AssistantDto> UpdateAssistantAsync(Guid id, AssistantInputDto input, CancellationToken cancellationToken) =>
        SendAsync<AssistantDto>(HttpMethod.Put, $"assistants/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteAssistantAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"assistants/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<UsageDto> GetAssistantUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<UsageDto>(HttpMethod.Get, $"assistants/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<AssistantTestDto> TestAssistantAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<AssistantTestDto>(HttpMethod.Post, $"assistants/{id}/test", null, cancellationToken);

    /// <inheritdoc />
    public Task<AssistantModelsDto> ListAssistantModelsAsync(AssistantModelsInputDto input, CancellationToken cancellationToken) =>
        SendAsync<AssistantModelsDto>(HttpMethod.Post, "assistants/models", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> GetProjectCategoriesAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<string>>(HttpMethod.Get, "projects/categories", null, cancellationToken);

    /// <inheritdoc />
    public Task<ProjectDto> ConfigureProjectAsync(Guid id, NeuRail.Core.Model.ProjectConfiguration configuration, CancellationToken cancellationToken) =>
        SendAsync<ProjectDto>(HttpMethod.Put, $"projects/{id}/configuration", JsonContent.Create(configuration, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<DocumentStoreSetupDto> GetDocumentStoreSetupAsync(CancellationToken cancellationToken) =>
        SendAsync<DocumentStoreSetupDto>(HttpMethod.Get, "document-stores/setup", null, cancellationToken);

    /// <inheritdoc />
    public Task<DocumentStorePageDto> GetDocumentStoresAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"document-stores?page={page}&pageSize={pageSize}");
        if (!string.IsNullOrWhiteSpace(search))
        {
            path += "&search=" + Uri.EscapeDataString(search);
        }

        return SendAsync<DocumentStorePageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<DocumentStoreDto> CreateDocumentStoreAsync(DocumentStoreInputDto input, CancellationToken cancellationToken) =>
        SendAsync<DocumentStoreDto>(HttpMethod.Post, "document-stores", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<DocumentStoreDto> UpdateDocumentStoreAsync(Guid id, DocumentStoreInputDto input, CancellationToken cancellationToken) =>
        SendAsync<DocumentStoreDto>(HttpMethod.Put, $"document-stores/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteDocumentStoreAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"document-stores/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<UsageDto> GetDocumentStoreUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<UsageDto>(HttpMethod.Get, $"document-stores/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<StoreBrowseDto> BrowseDocumentStoreAsync(Guid id, string? path, CancellationToken cancellationToken) =>
        SendAsync<StoreBrowseDto>(
            HttpMethod.Get,
            string.IsNullOrEmpty(path) ? $"document-stores/{id}/browse" : $"document-stores/{id}/browse?path={Uri.EscapeDataString(path)}",
            null,
            cancellationToken);

    /// <inheritdoc />
    public Task<StoreTestDto> TestDocumentStoreAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<StoreTestDto>(HttpMethod.Post, $"document-stores/{id}/test", null, cancellationToken);

    /// <inheritdoc />
    public Task<SearchIndexDto> GetSearchIndexAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<SearchIndexDto>(HttpMethod.Get, $"document-stores/{id}/index", null, cancellationToken);

    /// <inheritdoc />
    public Task<SearchIndexDto> SetSearchIndexAsync(Guid id, SearchIndexInputDto input, CancellationToken cancellationToken) =>
        SendAsync<SearchIndexDto>(HttpMethod.Put, $"document-stores/{id}/index", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task RemoveSearchIndexAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"document-stores/{id}/index", cancellationToken);

    /// <inheritdoc />
    public Task<IndexBuildDto> BuildSearchIndexAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<IndexBuildDto>(HttpMethod.Post, $"document-stores/{id}/index/build", null, cancellationToken);

    /// <inheritdoc />
    public Task<StoreEntryDto> UploadStoreFileAsync(Guid id, string? folder, string fileName, Stream content, CancellationToken cancellationToken)
    {
        var form = new MultipartFormDataContent { { new StreamContent(content), "file", fileName } };
        var path = string.IsNullOrEmpty(folder) ? $"document-stores/{id}/files" : $"document-stores/{id}/files?folder={Uri.EscapeDataString(folder)}";
        return SendAsync<StoreEntryDto>(HttpMethod.Post, path, form, cancellationToken);
    }

    /// <inheritdoc />
    public Task DeleteStoreFileAsync(Guid id, string path, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"document-stores/{id}/files?path={Uri.EscapeDataString(path)}", cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ToolDto>> GetToolsAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<ToolDto>>(HttpMethod.Get, "tools", null, cancellationToken);

    /// <inheritdoc />
    public Task<ToolsStatusDto> GetToolsStatusAsync(CancellationToken cancellationToken) =>
        SendAsync<ToolsStatusDto>(HttpMethod.Get, "tools/status", null, cancellationToken);

    /// <inheritdoc />
    public Task<ToolDto> CreateToolAsync(ToolInputDto input, CancellationToken cancellationToken) =>
        SendAsync<ToolDto>(HttpMethod.Post, "tools", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<ToolDto> UpdateToolAsync(Guid id, ToolInputDto input, CancellationToken cancellationToken) =>
        SendAsync<ToolDto>(HttpMethod.Put, $"tools/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteToolAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"tools/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<UsageDto> GetToolUsageAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<UsageDto>(HttpMethod.Get, $"tools/{id}/usage", null, cancellationToken);

    /// <inheritdoc />
    public Task<ToolTestResultDto> TestToolAsync(Guid id, ToolTestDto input, CancellationToken cancellationToken) =>
        SendAsync<ToolTestResultDto>(HttpMethod.Post, $"tools/{id}/test", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ToolDto>> GetPendingToolsAsync(Guid projectId, IReadOnlyList<string> names, CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<ToolDto>>(
            HttpMethod.Post, $"projects/{projectId}/tool-confirmations/pending", JsonContent.Create(new ToolPendingDto(names), options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task ConfirmToolsAsync(Guid projectId, IReadOnlyList<ToolConfirmationItemDto> tools, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"projects/{projectId}/tool-confirmations", JsonContent.Create(new ToolConfirmationDto(tools), options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<EnvironmentDto> GetEnvironmentAsync(bool refresh, CancellationToken cancellationToken) =>
        SendAsync<EnvironmentDto>(HttpMethod.Get, refresh ? "environment?refresh=true" : "environment", null, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<StoredFileDto>> GetFilesAsync(Guid projectId, CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<StoredFileDto>>(HttpMethod.Get, $"projects/{projectId}/files", null, cancellationToken);

    /// <inheritdoc />
    public Task<StoredFileDto> UploadFileAsync(Guid projectId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        var form = new MultipartFormDataContent { { new StreamContent(content), "file", fileName } };
        return SendAsync<StoredFileDto>(HttpMethod.Post, $"projects/{projectId}/files", form, cancellationToken);
    }

    /// <inheritdoc />
    public Task DeleteFileAsync(Guid projectId, Guid fileId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"projects/{projectId}/files/{fileId}", cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CredentialKindDto>> GetCredentialKindsAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<CredentialKindDto>>(HttpMethod.Get, "credential-kinds", null, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CredentialDto>> GetCredentialsAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<CredentialDto>>(HttpMethod.Get, "credentials", null, cancellationToken);

    /// <inheritdoc />
    public Task<CredentialDto> CreateCredentialAsync(CredentialInputDto input, CancellationToken cancellationToken) =>
        SendAsync<CredentialDto>(HttpMethod.Post, "credentials", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<CredentialDto> UpdateCredentialAsync(Guid id, CredentialInputDto input, CancellationToken cancellationToken) =>
        SendAsync<CredentialDto>(HttpMethod.Put, $"credentials/{id}", JsonContent.Create(input, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task DeleteCredentialAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"credentials/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<CredentialTestDto> TestCredentialAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<CredentialTestDto>(HttpMethod.Post, $"credentials/{id}/test", null, cancellationToken);

    /// <inheritdoc />
    public Task<LimitsDto> GetLimitsAsync(CancellationToken cancellationToken) =>
        SendAsync<LimitsDto>(HttpMethod.Get, "limits", null, cancellationToken);

    /// <inheritdoc />
    public Task<PreferencesDto> SavePreferencesAsync(PreferencesChangeDto change, CancellationToken cancellationToken) =>
        SendAsync<PreferencesDto>(HttpMethod.Put, "preferences", JsonContent.Create(change, options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public Task<StorageUsageDto> GetStorageAsync(CancellationToken cancellationToken) =>
        SendAsync<StorageUsageDto>(HttpMethod.Get, "storage", null, cancellationToken);

    /// <inheritdoc />
    public Task<ArtifactsClearedDto> ClearArtifactsAsync(Guid projectId, bool rendersOnly, CancellationToken cancellationToken) =>
        SendAsync<ArtifactsClearedDto>(HttpMethod.Post, $"projects/{projectId}/artifacts/clear", JsonContent.Create(new ArtifactClearDto(rendersOnly), options: JsonSerializerOptions.Web), cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationSummaryDto>> GetConversationsAsync(Guid? projectId, CancellationToken cancellationToken) =>
        await SendAsync<List<ConversationSummaryDto>>(HttpMethod.Get, projectId is { } id ? $"conversations?projectId={id}" : "conversations", null, cancellationToken);

    /// <inheritdoc />
    public Task<ConversationDto> GetConversationAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<ConversationDto>(HttpMethod.Get, $"conversations/{id}", null, cancellationToken);

    /// <inheritdoc />
    public Task DeleteConversationAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"conversations/{id}", cancellationToken);

    /// <inheritdoc />
    public Task DeleteConversationsAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, "conversations", cancellationToken);

    /// <inheritdoc />
    public Task<AccountDto> GetAccountAsync(CancellationToken cancellationToken) =>
        SendAsync<AccountDto>(HttpMethod.Get, "account", null, cancellationToken);

    /// <inheritdoc />
    public Task<AccountDto> SaveProfileAsync(ProfileInputDto input, CancellationToken cancellationToken) =>
        SendAsync<AccountDto>(HttpMethod.Put, "account/profile", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task SendEmailCodeAsync(EmailCodeRequestDto input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "account/email/code", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task<AccountDto> ChangeEmailAsync(EmailChangeDto input, CancellationToken cancellationToken) =>
        SendAsync<AccountDto>(HttpMethod.Post, "account/email", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task<AccountDto> SetEmailAsync(EmailSetDto input, CancellationToken cancellationToken) =>
        SendAsync<AccountDto>(HttpMethod.Put, "account/email", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task<AccountDto> ChangeUserNameAsync(UserNameChangeDto input, CancellationToken cancellationToken) =>
        SendAsync<AccountDto>(HttpMethod.Put, "account/username", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task ChangePasswordAsync(PasswordChangeDto input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, "account/password", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task SendPasswordCodeAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "account/password/code", cancellationToken);

    /// <inheritdoc />
    public Task ResetPasswordAsync(PasswordResetDto input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "account/password/reset", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task SignOutAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "account/sign-out", cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<WidgetDescriptor>> GetWidgetsAsync(CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<WidgetDescriptor>>(HttpMethod.Get, "widgets", null, cancellationToken);

    /// <inheritdoc />
    public Task<WorkflowDto> GetWorkflowAsync(Guid projectId, string workflowId, CancellationToken cancellationToken) =>
        SendAsync<WorkflowDto>(HttpMethod.Get, $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}", null, cancellationToken);

    /// <inheritdoc />
    public Task<ProjectWorkflowDto> CreateWorkflowAsync(Guid projectId, WorkflowCreateDto input, CancellationToken cancellationToken) =>
        SendAsync<ProjectWorkflowDto>(HttpMethod.Post, $"projects/{projectId}/workflows", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task<WorkflowSavedDto> SaveWorkflowAsync(Guid projectId, WorkflowSaveDto save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);
        return SendAsync<WorkflowSavedDto>(
            HttpMethod.Put, $"projects/{projectId}/workflows/{Uri.EscapeDataString(save.Document.Id)}", Json(save), cancellationToken);
    }

    /// <inheritdoc />
    public Task<WorkflowHistoryDto> GetWorkflowHistoryAsync(Guid projectId, string workflowId, CancellationToken cancellationToken) =>
        SendAsync<WorkflowHistoryDto>(HttpMethod.Get, $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}/versions", null, cancellationToken);

    /// <inheritdoc />
    public Task<WorkflowVersionDetailDto> GetWorkflowVersionAsync(Guid projectId, string workflowId, int number, CancellationToken cancellationToken) =>
        SendAsync<WorkflowVersionDetailDto>(
            HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}/versions/{number}"), null, cancellationToken);

    /// <inheritdoc />
    public Task<WorkflowSavedDto> RestoreWorkflowVersionAsync(Guid projectId, string workflowId, int number, int version, CancellationToken cancellationToken) =>
        SendAsync<WorkflowSavedDto>(
            HttpMethod.Post,
            string.Create(CultureInfo.InvariantCulture, $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}/versions/{number}/restore"),
            Json(new WorkflowRestoreDto(version)),
            cancellationToken);

    /// <inheritdoc />
    public async Task<bool> ControlRunAsync(string runId, RunCommand command, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        var path = command switch
        {
            RunCommand.Step => "step",
            RunCommand.StepInto => "step-into",
            RunCommand.Continue => "continue",
            RunCommand.Pause => "pause",
            _ => "stop",
        };
        return await TakenAsync(SendAsync(HttpMethod.Post, $"runs/{Uri.EscapeDataString(runId)}/{path}", cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<bool> AnswerApprovalAsync(string runId, string approvalId, bool allow, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        ArgumentException.ThrowIfNullOrEmpty(approvalId);
        return TakenAsync(SendAsync(
            HttpMethod.Post, $"runs/{Uri.EscapeDataString(runId)}/approvals/{Uri.EscapeDataString(approvalId)}", Json(new ApprovalAnswerDto(allow)), cancellationToken));
    }

    // Whether a live run took a command or an answer.
    private static async Task<bool> TakenAsync(Task sending)
    {
        try
        {
            await sending.ConfigureAwait(false);
            return true;
        }
        catch (ApiException exception) when (exception.Status is 404 or 409)
        {
            // The run moved on, finished or was stopped meanwhile; its stream says where it is.
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PinDto>> GetPinsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken) =>
        await SendAsync<List<PinDto>>(HttpMethod.Get, PinsPath(projectId, workflowId), null, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<PinDto> PinAsync(Guid projectId, string workflowId, string widgetId, string portId, PinInputDto input, CancellationToken cancellationToken) =>
        SendAsync<PinDto>(HttpMethod.Put, PinPath(projectId, workflowId, widgetId, portId), Json(input), cancellationToken);

    /// <inheritdoc />
    public async Task UnpinAsync(Guid projectId, string workflowId, string widgetId, string portId, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(HttpMethod.Delete, PinPath(projectId, workflowId, widgetId, portId), cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException exception) when (exception.Status == 404)
        {
            // Already gone.
        }
    }

    private static string PinsPath(Guid projectId, string workflowId) => $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}/pins";

    private static string PinPath(Guid projectId, string workflowId, string widgetId, string portId) =>
        $"{PinsPath(projectId, workflowId)}/{Uri.EscapeDataString(widgetId)}/{Uri.EscapeDataString(portId)}";

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>?> ContinueWithEditsAsync(string runId, System.Text.Json.Nodes.JsonObject properties, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        try
        {
            await SendAsync(HttpMethod.Post, $"runs/{Uri.EscapeDataString(runId)}/continue-with-edits", Json(new ContinueEditsDto(properties)), cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (ApiException exception) when (exception.Status is 404 or 409)
        {
            // The run moved on, finished or was stopped meanwhile; its stream says where it is.
            return [];
        }
        catch (ApiException exception) when (exception.Status == 400)
        {
            return [.. exception.Errors.Values.SelectMany(messages => messages)];
        }
    }

    private static JsonContent Json<T>(T value) => JsonContent.Create(value, options: JsonSerializerOptions.Web);

    /// <inheritdoc />
    public Task<ArtifactListDto> GetArtifactsAsync(Guid projectId, string workflowId, string? widgetId, string? runId, CancellationToken cancellationToken)
    {
        var query = $"projects/{projectId}/artifacts?workflowId={Uri.EscapeDataString(workflowId)}"
            + (widgetId is null ? string.Empty : $"&widgetId={Uri.EscapeDataString(widgetId)}")
            + (runId is null ? string.Empty : $"&runId={Uri.EscapeDataString(runId)}");
        return SendAsync<ArtifactListDto>(HttpMethod.Get, query, null, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ArtifactDetailDto?> GetArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken)
    {
        try
        {
            return await SendAsync<ArtifactDetailDto>(HttpMethod.Get, ArtifactPath(projectId, artifactId), null, cancellationToken).ConfigureAwait(false);
        }
        catch (ApiException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<ArtifactContentDto> GetArtifactContentAsync(Guid projectId, string artifactId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendCoreAsync(HttpMethod.Get, ArtifactPath(projectId, artifactId) + "/content", null, cancellationToken).ConfigureAwait(false);
            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return mediaType is "application/json" or "text/plain"
                ? new ArtifactContentDto(mediaType, Text: System.Text.Encoding.UTF8.GetString(bytes))
                : new ArtifactContentDto(mediaType, Bytes: bytes);
        }
        catch (ApiException exception) when (exception.Status is 403 or 404 or 413)
        {
            return new ArtifactContentDto("application/octet-stream", Problem: exception.Message);
        }
    }

    /// <inheritdoc />
    public Task PinArtifactAsync(Guid projectId, string artifactId, bool pinned, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, ArtifactPath(projectId, artifactId) + "/pin", Json(new ArtifactPinDto(pinned)), cancellationToken);

    /// <inheritdoc />
    public Task DeleteArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, ArtifactPath(projectId, artifactId), cancellationToken);

    /// <inheritdoc />
    public Task<DecisionsDto> GetDecisionsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken) =>
        SendAsync<DecisionsDto>(HttpMethod.Get, $"projects/{projectId}/decisions?workflowId={Uri.EscapeDataString(workflowId)}", null, cancellationToken);

    /// <summary>The address that downloads a file a widget made (DEC-099), relative to the app's base, for a link.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The file's artifact id.</param>
    /// <returns>The relative address.</returns>
    public static string DownloadUri(Guid projectId, string artifactId) => Root + ArtifactPath(projectId, artifactId) + "/download";

    /// <summary>The address that downloads a file of a document store (R6.13), relative to the app's base, for a link.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <returns>The relative address.</returns>
    public static string StoreFileUri(string store, string path) => $"{Root}store-files?store={Uri.EscapeDataString(store)}&path={Uri.EscapeDataString(path)}";

    private static string ArtifactPath(Guid projectId, string artifactId) => $"projects/{projectId}/artifacts/{Uri.EscapeDataString(artifactId)}";

    /// <inheritdoc />
    public async IAsyncEnumerable<RunEvent> RunWorkflowAsync(
        Guid projectId, RunRequestDto request, [EnumeratorCancellation] CancellationToken cancellationToken, Action<RunWaits.Accepted>? accepted = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var response = await SendCoreAsync(
            HttpMethod.Post, $"projects/{projectId}/workflows/{Uri.EscapeDataString(request.Document.Id)}/runs", Json(request), cancellationToken, stream: true)
            .ConfigureAwait(false);
        if (accepted is not null && response.Headers.TryGetValues(RunWaits.RunIdHeader, out var ids) && ids.FirstOrDefault() is { Length: > 0 } runId)
        {
            accepted(new RunWaits.Accepted(runId, response.Headers.TryGetValues(RunWaits.WaitsHeader, out var waits) ? waits.FirstOrDefault() : null));
        }

        await foreach (var runEvent in ReadRunEventsAsync(response, cancellationToken).ConfigureAwait(false))
        {
            yield return runEvent;
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RunEvent> FollowRunAsync(string runId, int after, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        using var response = await SendCoreAsync(
            HttpMethod.Get, string.Create(CultureInfo.InvariantCulture, $"runs/{Uri.EscapeDataString(runId)}/events?after={Math.Max(0, after)}"), null, cancellationToken, stream: true)
            .ConfigureAwait(false);
        await foreach (var runEvent in ReadRunEventsAsync(response, cancellationToken).ConfigureAwait(false))
        {
            yield return runEvent;
        }
    }

    /// <inheritdoc />
    public async Task<ActiveRunDto?> GetActiveRunAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(workflowId);
        using var response = await SendCoreAsync(HttpMethod.Get, $"projects/{projectId}/workflows/{Uri.EscapeDataString(workflowId)}/runs/active", null, cancellationToken)
            .ConfigureAwait(false);
        return response.StatusCode == System.Net.HttpStatusCode.NoContent
            ? null
            : await response.Content.ReadFromJsonAsync<ActiveRunDto>(JsonSerializerOptions.Web, cancellationToken).ConfigureAwait(false);
    }

    // A run stream's events, whichever endpoint sends it (R8.14).
    private static async IAsyncEnumerable<RunEvent> ReadRunEventsAsync(HttpResponseMessage response, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
        await foreach (var data in ServerSentEvents.ReadAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            if (JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web) is { } runEvent)
            {
                yield return runEvent;
            }
        }
    }

    /// <inheritdoc />
    public Task<ImportResultDto> ImportProjectAsync(ImportDto import, CancellationToken cancellationToken) =>
        SendAsync<ImportResultDto>(HttpMethod.Post, "projects/import", Json(import), cancellationToken);

    /// <inheritdoc />
    public Task<ProjectDto> DuplicateProjectAsync(Guid projectId, CancellationToken cancellationToken) =>
        SendAsync<ProjectDto>(HttpMethod.Post, $"projects/{projectId}/duplicate", null, cancellationToken);

    /// <inheritdoc />
    public Task<CheckResultDto> CheckWorkflowAsync(Guid projectId, CheckRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendAsync<CheckResultDto>(
            HttpMethod.Post, $"projects/{projectId}/workflows/{Uri.EscapeDataString(request.Document.Id)}/check", Json(request), cancellationToken);
    }

    /// <inheritdoc />
    public Task<RunPageDto> GetRunsAsync(Guid? projectId, string? workflowId, RunStatus? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var path = string.Create(CultureInfo.InvariantCulture, $"runs?page={page}&pageSize={pageSize}");
        if (projectId is { } project)
        {
            path += "&projectId=" + project;
        }

        if (!string.IsNullOrEmpty(workflowId))
        {
            path += "&workflowId=" + Uri.EscapeDataString(workflowId);
        }

        if (status is { } wanted)
        {
            path += string.Create(CultureInfo.InvariantCulture, $"&status={(int)wanted}");
        }

        return SendAsync<RunPageDto>(HttpMethod.Get, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<RunDetailDto> GetRunAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<RunDetailDto>(HttpMethod.Get, $"runs/{id}", null, cancellationToken);

    /// <inheritdoc />
    public Task DeleteRunAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"runs/{id}", cancellationToken);

    /// <inheritdoc />
    public Task<RunsDeletedDto> DeleteRunsBeforeAsync(DateTime before, Guid? projectId, CancellationToken cancellationToken)
    {
        var path = "runs?before=" + Uri.EscapeDataString(before.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        if (projectId is { } project)
        {
            path += "&projectId=" + project;
        }

        return SendAsync<RunsDeletedDto>(HttpMethod.Delete, path, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TemplateDto>> GetTemplatesAsync(string? search, string? category, CancellationToken cancellationToken)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add("search=" + Uri.EscapeDataString(search));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query.Add("category=" + Uri.EscapeDataString(category));
        }

        return SendAsync<IReadOnlyList<TemplateDto>>(HttpMethod.Get, query.Count == 0 ? "templates" : "templates?" + string.Join('&', query), null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<TemplateDto> SaveTemplateAsync(Guid projectId, TemplateInputDto input, CancellationToken cancellationToken) =>
        SendAsync<TemplateDto>(HttpMethod.Post, $"projects/{projectId}/template", Json(input), cancellationToken);

    /// <inheritdoc />
    public Task<ImportResultDto> UseTemplateAsync(string id, CancellationToken cancellationToken) =>
        SendAsync<ImportResultDto>(HttpMethod.Post, $"templates/{Uri.EscapeDataString(id)}/use", null, cancellationToken);

    /// <inheritdoc />
    public Task CheckExportAsync(Guid projectId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"projects/{projectId}/export?check=true", cancellationToken);

    /// <inheritdoc />
    public Task DeleteTemplateAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Delete, $"templates/{id}", cancellationToken);

    // A write whose answer has no body, such as 204 No Content.
    private async Task SendAsync(HttpMethod method, string path, HttpContent content, CancellationToken cancellationToken) =>
        (await SendCoreAsync(method, path, content, cancellationToken).ConfigureAwait(false)).Dispose();

    // A call whose answer has a JSON body.
    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var response = await SendCoreAsync(method, path, content, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, cancellationToken).ConfigureAwait(false)
            ?? throw new ApiException("The server sent an empty answer.", (int)response.StatusCode);
    }

    // A call whose answer has no body, such as a delete.
    private async Task SendAsync(HttpMethod method, string path, CancellationToken cancellationToken) =>
        (await SendCoreAsync(method, path, null, cancellationToken).ConfigureAwait(false)).Dispose();

    // Sends the request with the antiforgery token on writes; failures become ApiExceptions.
    // With stream set, the answer is handed over as soon as its headers arrive, and the browser streams its body.
    private async Task<HttpResponseMessage> SendCoreAsync(
        HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken, bool stream = false)
    {
        using var request = new HttpRequestMessage(method, Root + path) { Content = content };
        if (stream)
        {
            request.SetBrowserResponseStreamingEnabled(true);
        }

        if (method != HttpMethod.Get && antiforgery.GetAntiforgeryToken() is { } token)
        {
            request.Headers.Add(AntiforgeryHeader, token.Value);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new ApiException("NeuRail can't reach the server. Check the connection and try again.", ApiException.Unreachable, innerException: exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiException("The server took too long to answer. Try again.", ApiException.Unreachable, innerException: exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await ToExceptionAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<ApiException> ToExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        Problem? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<Problem>(JsonSerializerOptions.Web, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // Not a ProblemDetails body (an empty 401, or a proxy's HTML page); fall back to the status.
        }

        var message = problem?.Detail ?? problem?.Title ?? $"The server answered {status}.";
        return new ApiException(message, status, problem?.Errors);
    }

    /// <summary>The parts of a ProblemDetails body the pages use.</summary>
    private sealed record Problem(string? Title, string? Detail, Dictionary<string, string[]>? Errors);
}
