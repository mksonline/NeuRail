using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>Runs over server-sent events (demo steps 9 to 11): the whole workflow, Run this step, and what stops a run before it starts.</summary>
public sealed class RunApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_HelloWorldWithTheEchoModel_StreamsEveryStepAndTheResult()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);

        var (response, events) = await RunAsync(new RunRequestDto(HelloWorld));

        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.IsType<RunStarted>(events[0]);
        Assert.Equal(["name", "greeting", "llm", "result"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        var result = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal(("result", "Greeting", "ECHO: Write a cheerful one-line hello to World."), (result.WidgetId, result.Title, ((JsonElement)result.Value!).GetString()));
        Assert.Equal(IssueCodes.OutputRepeatsInput, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Run_ThisStepAfterAFullRun_ReusesTheStepsBeforeIt()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        await RunAsync(new RunRequestDto(HelloWorld));

        var (_, events) = await RunAsync(new RunRequestDto(HelloWorld, TargetWidgetId: "llm"));

        Assert.Equal(["name:True", "greeting:True", "llm:False"], events.OfType<WidgetSucceeded>().Select(step => $"{step.WidgetId}:{step.FromCache}"));
    }

    [Fact]
    public async Task Run_WithoutTheCache_RunsEveryStep()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        await RunAsync(new RunRequestDto(HelloWorld));

        var (_, events) = await RunAsync(new RunRequestDto(HelloWorld, UseCache: false));

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.False(step.FromCache));
    }

    [Fact]
    public async Task Run_CredentialThatIsNotThere_FailsBeforeAnyStepWithFch5001()
    {
        var (response, events) = await RunAsync(new RunRequestDto(HelloWorld));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, events.Count);
        var completed = Assert.IsType<RunCompleted>(events[1]);
        Assert.Equal(RunStatus.Failed, completed.Status);
        var issue = Assert.Single(completed.Issues);
        Assert.Equal((IssueCodes.CredentialNotFound, IssueSeverity.Error, "widgets[2].properties.credential"), (issue.Code, issue.Severity, issue.Path));
    }

    [Fact]
    public async Task Run_CachedStepsOfAnotherWorkspace_AreNotReused()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        await RunAsync(new RunRequestDto(HelloWorld));
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        await other.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        var otherProject = await NeuRailAppFactory.CreateProjectAsync(other, "Hello World");

        var (_, events) = await RunAsync(new RunRequestDto(HelloWorld), other, otherProject);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.False(step.FromCache));
    }

    [Fact]
    public async Task Run_UnknownTarget_Is400()
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(HelloWorld, TargetWidgetId: "nope"), Ct);

        await AssertProblemAsync(response, "targetWidgetId");
    }

    [Fact]
    public async Task Run_AnotherWorkflowId_Is400()
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(HelloWorld with { Id = "other" }), Ct);

        await AssertProblemAsync(response, "document.id");
    }

    [Fact]
    public async Task Run_WithoutADocument_Is400()
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new { useCache = true }, Ct);

        await AssertProblemAsync(response, "document");
    }

    [Fact]
    public async Task Run_DocumentThatCantBeSaved_Is400AtItsPath()
    {
        var document = HelloWorld with { Widgets = [HelloWorld.Widgets[0], HelloWorld.Widgets[0]], Links = [] };

        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(document), Ct);

        await AssertProblemAsync(response, "document.widgets[1].id");
    }

    [Fact]
    public async Task Run_UnknownWorkflowOrAnotherWorkspacesProject_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var unknown = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/other/runs", new RunRequestDto(HelloWorld with { Id = "other" }), Ct);
        var tooLong = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/{new string('a', 65)}/runs", new RunRequestDto(HelloWorld), Ct);
        var foreign = await other.PostAsJsonAsync(RunPath(), new RunRequestDto(HelloWorld), Ct);

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound], new[] { unknown.StatusCode, tooLong.StatusCode, foreign.StatusCode });
    }

    [Fact]
    public async Task Run_WithoutAntiforgeryToken_Is400()
    {
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(HelloWorld), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"No error for {field}: {errors}");
    }

    private string RunPath(Guid? projectId = null) => $"api/v1/projects/{projectId ?? _projectId}/workflows/main/runs";

    private async Task<(HttpResponseMessage Response, List<RunEvent> Events)> RunAsync(RunRequestDto request, HttpClient? client = null, Guid? projectId = null)
    {
        var response = await (client ?? _client).PostAsJsonAsync(RunPath(projectId), request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return (response, events);
    }
}
