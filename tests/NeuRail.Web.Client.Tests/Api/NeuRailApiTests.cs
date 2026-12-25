using System.Net;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Api;

/// <summary>The typed API client: paths and verbs, the antiforgery header on writes, and errors as ApiExceptions.</summary>
public sealed class NeuRailApiTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid FileId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime Time = new(2026, 11, 1, 9, 30, 0, DateTimeKind.Utc);

    private static readonly Dictionary<string, (Func<INeuRailApi, CancellationToken, Task> Call, string Method, string Path, object? Answer)> Calls = new()
    {
        ["GetProjects"] = ((api, ct) => api.GetProjectsAsync(null, 1, 6, ct), "GET", "/api/v1/projects?page=1&pageSize=6", Page()),
        ["GetProjectsSearch"] = ((api, ct) => api.GetProjectsAsync("a b&c", 2, 12, ct), "GET", "/api/v1/projects?page=2&pageSize=12&search=a%20b%26c", Page()),
        ["GetProject"] = ((api, ct) => api.GetProjectAsync(Id, ct), "GET", $"/api/v1/projects/{Id}", Project()),
        ["CreateProject"] = ((api, ct) => api.CreateProjectAsync(new ProjectInputDto("N", "D"), ct), "POST", "/api/v1/projects", Project()),
        ["UpdateProject"] = ((api, ct) => api.UpdateProjectAsync(Id, new ProjectInputDto("N", null), ct), "PUT", $"/api/v1/projects/{Id}", Project()),
        ["DeleteProject"] = ((api, ct) => api.DeleteProjectAsync(Id, ct), "DELETE", $"/api/v1/projects/{Id}", null),
        ["ImportProject"] = ((api, ct) => ((IEditorApi)api).ImportProjectAsync(new ImportDto("{}"), ct), "POST", "/api/v1/projects/import", new ImportResultDto(Project(), [])),
        ["DuplicateProject"] = ((api, ct) => ((IEditorApi)api).DuplicateProjectAsync(Id, ct), "POST", $"/api/v1/projects/{Id}/duplicate", Project()),
        ["GetVariables"] = ((api, ct) => api.GetVariablesAsync(null, 1, 6, ct), "GET", "/api/v1/variables?page=1&pageSize=6", VariablePage()),
        ["GetVariablesSearch"] = ((api, ct) => api.GetVariablesAsync("a b&c", 2, 12, ct), "GET", "/api/v1/variables?page=2&pageSize=12&search=a%20b%26c", VariablePage()),
        ["CreateVariable"] = ((api, ct) => api.CreateVariableAsync(new VariableInputDto("N", VariableKind.Static, "1"), ct), "POST", "/api/v1/variables", Variable()),
        ["UpdateVariable"] = ((api, ct) => api.UpdateVariableAsync(Id, new VariableInputDto("N", VariableKind.Runtime, null), ct), "PUT", $"/api/v1/variables/{Id}", Variable()),
        ["DeleteVariable"] = ((api, ct) => api.DeleteVariableAsync(Id, ct), "DELETE", $"/api/v1/variables/{Id}", null),
        ["GetVariableUsage"] = ((api, ct) => api.GetVariableUsageAsync(Id, ct), "GET", $"/api/v1/variables/{Id}/usage", new UsageDto(["P"])),
        ["GetApiKeys"] = ((api, ct) => api.GetApiKeysAsync(null, 1, 6, ct), "GET", "/api/v1/api-keys?page=1&pageSize=6", ApiKeyPage()),
        ["GetApiKeysSearch"] = ((api, ct) => api.GetApiKeysAsync("a b&c", 2, 12, ct), "GET", "/api/v1/api-keys?page=2&pageSize=12&search=a%20b%26c", ApiKeyPage()),
        ["CreateApiKey"] = ((api, ct) => api.CreateApiKeyAsync(new ApiKeyCreateDto("N", null, "v"), ct), "POST", "/api/v1/api-keys", ApiKey()),
        ["UpdateApiKey"] = ((api, ct) => api.UpdateApiKeyAsync(Id, new ApiKeyUpdateDto("D", null), ct), "PUT", $"/api/v1/api-keys/{Id}", ApiKey()),
        ["DeleteApiKey"] = ((api, ct) => api.DeleteApiKeyAsync(Id, ct), "DELETE", $"/api/v1/api-keys/{Id}", null),
        ["GetApiKeyUsage"] = ((api, ct) => api.GetApiKeyUsageAsync(Id, ct), "GET", $"/api/v1/api-keys/{Id}/usage", new UsageDto(["P"])),
        ["GetDocumentStoreSetup"] = ((api, ct) => api.GetDocumentStoreSetupAsync(ct), "GET", "/api/v1/document-stores/setup", new DocumentStoreSetupDto([new StoreRootDto("Documents", false)], false, 1, [".md"])),
        ["GetDocumentStores"] = ((api, ct) => api.GetDocumentStoresAsync(null, 1, 6, ct), "GET", "/api/v1/document-stores?page=1&pageSize=6", StorePage()),
        ["GetDocumentStoresSearch"] = ((api, ct) => api.GetDocumentStoresAsync("a b&c", 2, 12, ct), "GET", "/api/v1/document-stores?page=2&pageSize=12&search=a%20b%26c", StorePage()),
        ["CreateDocumentStore"] = ((api, ct) => api.CreateDocumentStoreAsync(StoreInput(), ct), "POST", "/api/v1/document-stores", Store()),
        ["UpdateDocumentStore"] = ((api, ct) => api.UpdateDocumentStoreAsync(Id, StoreInput(), ct), "PUT", $"/api/v1/document-stores/{Id}", Store()),
        ["DeleteDocumentStore"] = ((api, ct) => api.DeleteDocumentStoreAsync(Id, ct), "DELETE", $"/api/v1/document-stores/{Id}", null),
        ["GetDocumentStoreUsage"] = ((api, ct) => api.GetDocumentStoreUsageAsync(Id, ct), "GET", $"/api/v1/document-stores/{Id}/usage", new UsageDto(["P"])),
        ["BrowseDocumentStore"] = ((api, ct) => api.BrowseDocumentStoreAsync(Id, null, ct), "GET", $"/api/v1/document-stores/{Id}/browse", new StoreBrowseDto("", [])),
        ["BrowseDocumentStoreFolder"] = ((api, ct) => api.BrowseDocumentStoreAsync(Id, "a b/c", ct), "GET", $"/api/v1/document-stores/{Id}/browse?path=a%20b%2Fc", new StoreBrowseDto("a b/c", [])),
        ["TestDocumentStore"] = ((api, ct) => api.TestDocumentStoreAsync(Id, ct), "POST", $"/api/v1/document-stores/{Id}/test", new StoreTestDto(true, "ok")),
        ["GetFiles"] = ((api, ct) => api.GetFilesAsync(Id, ct), "GET", $"/api/v1/projects/{Id}/files", Array.Empty<StoredFileDto>()),
        ["UploadFile"] = ((api, ct) => api.UploadFileAsync(Id, "notes.md", new MemoryStream("# Hi"u8.ToArray()), ct), "POST", $"/api/v1/projects/{Id}/files", new StoredFileDto(FileId, "notes.md", 4, Time)),
        ["DeleteFile"] = ((api, ct) => api.DeleteFileAsync(Id, FileId, ct), "DELETE", $"/api/v1/projects/{Id}/files/{FileId}", null),
        ["GetCredentialKinds"] = ((api, ct) => api.GetCredentialKindsAsync(ct), "GET", "/api/v1/credential-kinds", Array.Empty<CredentialKindDto>()),
        ["GetCredentials"] = ((api, ct) => api.GetCredentialsAsync(ct), "GET", "/api/v1/credentials", Array.Empty<CredentialDto>()),
        ["CreateCredential"] = ((api, ct) => api.CreateCredentialAsync(Input(), ct), "POST", "/api/v1/credentials", Credential()),
        ["UpdateCredential"] = ((api, ct) => api.UpdateCredentialAsync(Id, Input(), ct), "PUT", $"/api/v1/credentials/{Id}", Credential()),
        ["DeleteCredential"] = ((api, ct) => api.DeleteCredentialAsync(Id, ct), "DELETE", $"/api/v1/credentials/{Id}", null),
        ["TestCredential"] = ((api, ct) => api.TestCredentialAsync(Id, ct), "POST", $"/api/v1/credentials/{Id}/test", new CredentialTestDto(true, "It works.", null)),
        ["AnswerApproval"] = ((api, ct) => ((IEditorApi)api).AnswerApprovalAsync("run-1", "q/1", true, ct), "POST", "/api/v1/runs/run-1/approvals/q%2F1", null),
        ["GetLimits"] = ((api, ct) => api.GetLimitsAsync(ct), "GET", "/api/v1/limits", new LimitsDto(1024, [".md"])),
        ["SavePreferences"] = ((api, ct) => api.SavePreferencesAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), ct), "PUT", "/api/v1/preferences", PreferencesDto.Default),
        ["GetAccount"] = ((api, ct) => api.GetAccountAsync(ct), "GET", "/api/v1/account", Account()),
        ["SaveProfile"] = ((api, ct) => api.SaveProfileAsync(new ProfileInputDto("Ada", null, null), ct), "PUT", "/api/v1/account/profile", Account()),
        ["SendEmailCode"] = ((api, ct) => api.SendEmailCodeAsync(new EmailCodeRequestDto("ada@neurail.test"), ct), "POST", "/api/v1/account/email/code", null),
        ["ChangeEmail"] = ((api, ct) => api.ChangeEmailAsync(new EmailChangeDto("ada@neurail.test", "123456"), ct), "POST", "/api/v1/account/email", Account()),
        ["SetEmail"] = ((api, ct) => api.SetEmailAsync(new EmailSetDto("ada@neurail.test", "p"), ct), "PUT", "/api/v1/account/email", Account()),
        ["ChangeUserName"] = ((api, ct) => api.ChangeUserNameAsync(new UserNameChangeDto("ada", "p"), ct), "PUT", "/api/v1/account/username", Account()),
        ["ChangePassword"] = ((api, ct) => api.ChangePasswordAsync(new PasswordChangeDto("p", "q"), ct), "PUT", "/api/v1/account/password", null),
        ["SendPasswordCode"] = ((api, ct) => api.SendPasswordCodeAsync(ct), "POST", "/api/v1/account/password/code", null),
        ["ResetPassword"] = ((api, ct) => api.ResetPasswordAsync(new PasswordResetDto("123456", "q"), ct), "POST", "/api/v1/account/password/reset", null),
        ["SignOut"] = ((api, ct) => api.SignOutAsync(ct), "POST", "/api/v1/account/sign-out", null),
    };

    private static AccountDto Account() => new("ada", true, "ada@neurail.test", true, null, null, null, true);

    private readonly RecordingHandler _handler = new();
    private readonly HttpClient _http;

    public NeuRailApiTests() => _http = new HttpClient(_handler) { BaseAddress = new Uri("https://neurail.test/") };

    public static TheoryData<string> CallNames => new(Calls.Keys);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(CallNames))]
    public async Task Call_SendsItsVerbAndPathWithTheTokenOnWrites(string name)
    {
        var (call, method, path, answer) = Calls[name];
        _handler.Respond = _ => answer is null ? new HttpResponseMessage(HttpStatusCode.NoContent) : RecordingHandler.Json(answer);

        await call(CreateApi("token-1"), Token);

        var request = Assert.Single(_handler.Requests);
        Assert.Equal((method, path), (request.Method.Method, request.PathAndQuery));
        Assert.Equal(method == "GET" ? null : "token-1", request.AntiforgeryToken);
    }

    [Fact]
    public async Task Write_PageWithoutAToken_SendsNoHeader()
    {
        await CreateApi(null).DeleteProjectAsync(Id, Token);

        Assert.Null(Assert.Single(_handler.Requests).AntiforgeryToken);
    }

    [Fact]
    public async Task CreateProject_Input_IsSentAsCamelCaseJson()
    {
        _handler.Respond = _ => RecordingHandler.Json(Project());

        await CreateApi("token-1").CreateProjectAsync(new ProjectInputDto("Hello", "First"), Token);

        Assert.Equal("{\"name\":\"Hello\",\"description\":\"First\",\"category\":null}", Assert.Single(_handler.Requests).Body);
    }

    [Fact]
    public async Task CreateVariable_Input_IsSentWithTheKindAsText()
    {
        _handler.Respond = _ => RecordingHandler.Json(Variable());

        await CreateApi("token-1").CreateVariableAsync(new VariableInputDto("Audience", VariableKind.Runtime, null), Token);

        Assert.Equal("{\"name\":\"Audience\",\"kind\":\"runtime\",\"value\":null}", Assert.Single(_handler.Requests).Body);
    }

    [Fact]
    public async Task GetVariables_Answer_IsReadWithKindAndType()
    {
        _handler.Respond = _ => RecordingHandler.Text(
            "{\"items\":[{\"id\":\"11111111-1111-1111-1111-111111111111\",\"name\":\"On\",\"kind\":\"static\",\"value\":\"true\",\"type\":\"yesNo\"," +
            "\"createdAt\":\"2026-11-01T09:30:00Z\",\"updatedAt\":\"2026-11-01T09:30:00Z\"}],\"total\":1,\"page\":1,\"pageSize\":6}",
            HttpStatusCode.OK);

        var page = await CreateApi("token-1").GetVariablesAsync(null, 1, 6, Token);

        var variable = Assert.Single(page.Items);
        Assert.Equal((VariableKind.Static, VariableType.YesNo), (variable.Kind, variable.Type));
    }

    [Fact]
    public async Task SaveProfile_SendsTheDateOfBirthAsADate()
    {
        _handler.Respond = _ => RecordingHandler.Json(Account());

        await CreateApi("token-1").SaveProfileAsync(new ProfileInputDto("Ada", "+44 20 7946 0958", new DateOnly(1990, 12, 10)), Token);

        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(_handler.Requests).Body!);
        Assert.Equal("+44 20 7946 0958", body.RootElement.GetProperty("phoneNumber").GetString());
        Assert.Equal("1990-12-10", body.RootElement.GetProperty("dateOfBirth").GetString());
    }

    [Fact]
    public async Task SavePreferences_Change_SendsOnlyTheChangedValuesByTheirJsonNames()
    {
        _handler.Respond = _ => RecordingHandler.Text("{\"theme\":\"dark\",\"projectView\":\"list\"}", HttpStatusCode.OK);

        var saved = await CreateApi("token-1").SavePreferencesAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark, ProjectView: ListView.List), Token);

        Assert.Equal("{\"theme\":\"dark\",\"projectView\":\"list\"}", Assert.Single(_handler.Requests).Body);
        Assert.Equal(new PreferencesDto(ThemeMode.Dark, ListView.List), saved);
    }

    [Fact]
    public async Task GetProjects_Answer_IsReadWithTheWidgetsAndThePage()
    {
        _handler.Respond = _ => RecordingHandler.Text(
            "{\"items\":[{\"id\":\"" + Id + "\",\"name\":\"N\",\"description\":null,\"createdAt\":\"2026-11-01T09:30:00Z\",\"updatedAt\":\"2026-11-01T09:30:00Z\"," +
            "\"widgets\":[{\"type\":\"flowchemy.llm-chat\",\"name\":\"LLM Chat\",\"icon\":\"SmartToy\"}]}],\"total\":7,\"page\":2,\"pageSize\":6}",
            HttpStatusCode.OK);

        var page = await CreateApi("token-1").GetProjectsAsync(null, 2, 6, Token);

        Assert.Equal((7, 2, 6), (page.Total, page.Page, page.PageSize));
        Assert.Equal(new ProjectWidgetDto("flowchemy.llm-chat", "LLM Chat", "SmartToy"), Assert.Single(Assert.Single(page.Items).Widgets));
    }

    [Fact]
    public async Task UploadFile_File_IsSentAsTheFormFieldFile()
    {
        _handler.Respond = _ => RecordingHandler.Json(new StoredFileDto(FileId, "notes.md", 4, Time));

        var file = await CreateApi("token-1").UploadFileAsync(Id, "notes.md", new MemoryStream("# Hi"u8.ToArray()), Token);

        var body = Assert.Single(_handler.Requests).Body!;
        Assert.Contains("name=file; filename=notes.md", body, StringComparison.Ordinal);
        Assert.Contains("# Hi", body, StringComparison.Ordinal);
        Assert.Equal(FileId, file.Id);
    }

    [Fact]
    public async Task RunWorkflow_EventStream_IsReadEventByEventWithTheToken()
    {
        const string Stream = "data: {\"type\":\"runStarted\",\"runId\":\"r1\",\"workflowId\":\"main\"}\n\n"
            + ": a comment\n"
            + "data: {\"type\":\"widgetStarted\",\"widgetId\":\"a\"}\n\n"
            + "data: {\"type\":\"runCompleted\",\"status\":\"succeeded\",\"issues\":[],\"elapsedMilliseconds\":3}\n\n";
        _handler.Respond = _ => RecordingHandler.Text(Stream, HttpStatusCode.OK, "text/event-stream");
        var request = new RunRequestDto(new Core.Model.WorkflowDocument { Id = "main", Name = "Main" }, UseCache: false, TargetWidgetId: "a");

        var events = new List<Core.Runs.RunEvent>();
        await foreach (var runEvent in CreateApi("token-1").RunWorkflowAsync(Id, request, Token))
        {
            events.Add(runEvent);
        }

        Assert.Equal(["RunStarted", "WidgetStarted", "RunCompleted"], events.Select(runEvent => runEvent.GetType().Name));
        var sent = Assert.Single(_handler.Requests);
        Assert.Equal(("POST", $"/api/v1/projects/{Id}/workflows/main/runs", "token-1"), (sent.Method.Method, sent.PathAndQuery, sent.AntiforgeryToken));
        Assert.Contains("\"useCache\":false,\"targetWidgetId\":\"a\"", sent.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunWorkflow_StreamThatSaysItsRunAndItsWait_TellsTheCallerBeforeTheFirstEvent()
    {
        // R8.17: the run's id and what it waits for come as headers, so they are known while the run has no event yet.
        const string Stream = "data: {\"type\":\"runStarted\",\"runId\":\"r1\",\"workflowId\":\"main\"}\n\n";
        _handler.Respond = _ =>
        {
            var response = RecordingHandler.Text(Stream, HttpStatusCode.OK, "text/event-stream");
            response.Headers.Add(RunWaits.RunIdHeader, "r1");
            response.Headers.Add(RunWaits.WaitsHeader, RunWaits.Workspace);
            return response;
        };
        var request = new RunRequestDto(new Core.Model.WorkflowDocument { Id = "main", Name = "Main" });
        var order = new List<string>();

        await foreach (var runEvent in CreateApi("token-1").RunWorkflowAsync(Id, request, Token, accepted => order.Add($"{accepted.RunId}|{accepted.Waits}")))
        {
            order.Add(runEvent.GetType().Name);
        }

        Assert.Equal(["r1|workspace", "RunStarted"], order);
    }

    [Fact]
    public async Task RunWorkflow_StreamWithoutARunId_TellsTheCallerNothing()
    {
        _handler.Respond = _ => RecordingHandler.Text("data: {\"type\":\"runStarted\",\"runId\":\"r1\",\"workflowId\":\"main\"}\n\n", HttpStatusCode.OK, "text/event-stream");
        var request = new RunRequestDto(new Core.Model.WorkflowDocument { Id = "main", Name = "Main" });
        var told = 0;

        await foreach (var _ in CreateApi("token-1").RunWorkflowAsync(Id, request, Token, _ => told++))
        {
        }

        Assert.Equal(0, told);
    }

    [Theory]
    [InlineData(RunCommand.Pause, "pause")]
    [InlineData(RunCommand.Step, "step")]
    [InlineData(RunCommand.StepInto, "step-into")]
    [InlineData(RunCommand.Continue, "continue")]
    [InlineData(RunCommand.Stop, "stop")]
    public async Task ControlRun_EachCommand_IsPostedToTheRunAndARunThatMovedOnIsNotAnError(RunCommand command, string path)
    {
        var taken = await CreateApi("token-1").ControlRunAsync("r1", command, Token);
        _handler.Respond = _ => RecordingHandler.Text("{\"title\":\"The run isn't running.\",\"status\":409}", HttpStatusCode.Conflict, "application/problem+json");
        var movedOn = await CreateApi("token-1").ControlRunAsync("r1", command, Token);
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        var gone = await CreateApi("token-1").ControlRunAsync("r1", command, Token);

        Assert.Equal((true, false, false), (taken, movedOn, gone));
        Assert.All(_handler.Requests, sent => Assert.Equal(("POST", $"/api/v1/runs/r1/{path}", "token-1"), (sent.Method.Method, sent.PathAndQuery, sent.AntiforgeryToken)));
    }

    [Fact]
    public async Task RunWorkflow_Refused_IsAnApiException()
    {
        _handler.Respond = _ => RecordingHandler.Text("{\"title\":\"The workflow can't run.\",\"status\":400}", HttpStatusCode.BadRequest, "application/problem+json");
        var request = new RunRequestDto(new Core.Model.WorkflowDocument { Id = "main", Name = "Main" });

        var exception = await Assert.ThrowsAsync<ApiException>(async () =>
        {
            await foreach (var _ in CreateApi("token-1").RunWorkflowAsync(Id, request, Token))
            {
            }
        });

        Assert.Equal(400, exception.Status);
    }

    [Fact]
    public async Task Answer_ValidationProblem_BecomesAnApiExceptionWithTheFieldProblems()
    {
        _handler.Respond = _ => RecordingHandler.Text(
            "{\"title\":\"The project has problems.\",\"status\":400,\"errors\":{\"name\":[\"Enter a name.\"]}}", HttpStatusCode.BadRequest, "application/problem+json");

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").CreateProjectAsync(new ProjectInputDto("", null), Token));

        Assert.Equal(("The project has problems.", 400), (exception.Message, exception.Status));
        Assert.Equal(["Enter a name."], exception.Errors["name"]);
    }

    [Fact]
    public async Task Answer_ProblemWithDetail_UsesTheDetail()
    {
        _handler.Respond = _ => RecordingHandler.Text(
            "{\"title\":\"Bad request\",\"detail\":\"Reload the page and try again.\",\"status\":400}", HttpStatusCode.BadRequest, "application/problem+json");

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").DeleteProjectAsync(Id, Token));

        Assert.Equal("Reload the page and try again.", exception.Message);
        Assert.Empty(exception.Errors);
    }

    [Theory]
    [InlineData("<html>Bad gateway</html>", HttpStatusCode.BadGateway, "text/html")]
    [InlineData("", HttpStatusCode.Unauthorized, "application/json")]
    public async Task Answer_ErrorWithoutProblemDetails_NamesTheStatus(string body, HttpStatusCode status, string mediaType)
    {
        _handler.Respond = _ => RecordingHandler.Text(body, status, mediaType);

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").GetProjectsAsync(null, 1, 6, Token));

        Assert.Equal(($"The server answered {(int)status}.", (int)status), (exception.Message, exception.Status));
    }

    [Fact]
    public async Task Answer_NullBody_IsAnError()
    {
        _handler.Respond = _ => RecordingHandler.Text("null", HttpStatusCode.OK);

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").GetLimitsAsync(Token));

        Assert.Equal("The server sent an empty answer.", exception.Message);
    }

    [Fact]
    public async Task Send_ServerUnreachable_IsAnApiExceptionWithoutStatus()
    {
        var failure = new HttpRequestException("No connection could be made.");
        _handler.Respond = _ => throw failure;

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").GetProjectsAsync(null, 1, 6, Token));

        Assert.Equal(ApiException.Unreachable, exception.Status);
        Assert.StartsWith("NeuRail can't reach the server.", exception.Message, StringComparison.Ordinal);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task Send_ServerTooSlow_IsAnApiExceptionWithoutStatus()
    {
        _handler.Respond = _ => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

        var exception = await Assert.ThrowsAsync<ApiException>(() => CreateApi("token-1").GetProjectsAsync(null, 1, 6, Token));

        Assert.Equal((ApiException.Unreachable, "The server took too long to answer. Try again."), (exception.Status, exception.Message));
    }

    [Fact]
    public async Task Send_CallerCancels_ThrowsTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateApi("token-1").GetProjectsAsync(null, 1, 6, cancellation.Token));
    }

    public void Dispose() => _http.Dispose();

    private static ProjectDto Project() => new(Id, "N", null, Time, Time, []);

    private static ProjectPageDto Page() => new([Project()], 1, 1, 6);

    private static VariableDto Variable() => new(Id, "N", VariableKind.Static, "1", VariableType.Number, Time, Time);

    private static VariablePageDto VariablePage() => new([Variable()], 1, 1, 6);

    private static ApiKeyDto ApiKey() => new(Id, "N", null, Time, Time, Time);

    private static ApiKeyPageDto ApiKeyPage() => new([ApiKey()], 1, 1, 6);

    private static DocumentStoreInputDto StoreInput() => new("N", null, DocumentStoreKind.Local, "Documents", "", false, false, null);

    private static DocumentStoreDto Store() => new(Id, "N", null, DocumentStoreKind.Local, "Documents", "", false, false, [".md"], null, null, Time, Time);

    private static DocumentStorePageDto StorePage() => new([Store()], 1, 1, 6);

    private static CredentialDto Credential() => new(Id, "Echo", "echo", new Dictionary<string, string>(), false, true, Time);

    private static CredentialInputDto Input() => new("Echo", "echo", new Dictionary<string, string?>(), new Dictionary<string, string?>());

    private NeuRailApi CreateApi(string? token) => new(_http, new FakeAntiforgery(token));
}
