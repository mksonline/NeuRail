using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flowchemy.Core.Model;
using Flowchemy.Core.Serialization;
using Flowchemy.Core.Validation;
using Flowchemy.TestKit;
using Flowchemy.Web.Client.Api;
using DocumentStoreKind = Flowchemy.Web.Client.Api.DocumentStoreKind;
using StoreSensitivity = Flowchemy.Web.Client.Api.StoreSensitivity;

namespace Flowchemy.Web.Tests.Api;

/// <summary>Check (R1.24, R1.58, demo step 24): every issue a run would stop on, without running, and a cost estimate.</summary>
public sealed class CheckApiTests : IAsyncLifetime
{
    private readonly FlowchemyAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@flowchemy.test");
        _projectId = await FlowchemyAppFactory.CreateProjectAsync(_client, "Hello World");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Check_CredentialThatIsNotThere_IsAnErrorAtItsWidget()
    {
        var result = await CheckAsync(HelloWorld);

        var issue = Assert.Single(result.Issues, issue => issue.Issue.Code == IssueCodes.CredentialNotFound);
        Assert.Equal(("llm", IssueSeverity.Error), (issue.WidgetId, issue.Issue.Severity));
    }

    [Fact]
    public async Task Check_ReadyWorkflowBeforeAnyRun_CountsModelCallsWithoutInputTokens()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);

        var result = await CheckAsync(HelloWorld);

        Assert.DoesNotContain(result.Issues, issue => issue.Issue.Severity == IssueSeverity.Error);
        Assert.Equal((1, 0, (int?)null, (DateTime?)null), (result.Estimate.ModelCalls, result.Estimate.ExternalCalls, result.Estimate.InputTokens, result.Estimate.FromRunAt));
        Assert.Empty(result.Upgrades);
    }

    [Fact]
    public async Task Check_AfterARun_EstimatesTokensFromIt()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        var run = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/runs", new RunRequestDto(HelloWorld), Ct);
        await run.Content.ReadAsStringAsync(Ct);

        var result = await CheckAsync(HelloWorld);

        Assert.NotNull(result.Estimate.FromRunAt);
        Assert.True(result.Estimate.InputTokens > 0);
        Assert.True(result.Estimate.OutputTokens > 0);
    }

    [Fact]
    public async Task Check_ConfidentialStoreSavedToAnotherStore_ShowsFch5009()
    {
        await CreateStoreAsync("Secret", StoreSensitivity.Confidential);
        await CreateStoreAsync("Shared", StoreSensitivity.Internal);
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }),
                Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Shared", ["path"] = "copy.md" }),
            ],
            Links = [new Link("loader.documents", "save.text")],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Equal(("save", IssueSeverity.Error), (issue.WidgetId, issue.Issue.Severity));
    }

    [Fact]
    public async Task Check_AnotherWorkspacesProjectOrUnknownWorkflow_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@flowchemy.test");

        var foreign = await other.PostAsJsonAsync(CheckPath(), new CheckRequestDto(HelloWorld), Ct);
        var unknown = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/other/check", new CheckRequestDto(HelloWorld with { Id = "other" }), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (foreign.StatusCode, unknown.StatusCode));
    }

    [Fact]
    public async Task Check_WithoutADocument_Is400()
    {
        var response = await _client.PostAsJsonAsync(CheckPath(), new { }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Check_WithoutAntiforgeryToken_Is400()
    {
        _client.DefaultRequestHeaders.Remove(FlowchemyAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync(CheckPath(), new CheckRequestDto(HelloWorld), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    private string CheckPath() => $"api/v1/projects/{_projectId}/workflows/main/check";

    private async Task CreateStoreAsync(string name, StoreSensitivity sensitivity)
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto(name, null, DocumentStoreKind.Uploaded, null, null, false, true, null, sensitivity), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<CheckResultDto> CheckAsync(WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync(CheckPath(), new CheckRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
    }
}
