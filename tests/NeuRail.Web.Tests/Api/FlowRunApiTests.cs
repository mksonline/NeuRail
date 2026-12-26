using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>Run inputs for Start (R2.15, demo step 11): the run endpoint takes them checked and size-limited, and a run branches on them.</summary>
public sealed class FlowRunApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument Review { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("start", "flowchemy.start", new JsonObject { ["inputs"] = new JsonObject { ["margin"] = "number, required" } }),
            Node("if", "flowchemy.if-else", new JsonObject { ["condition"] = "$var:margin < 0.10" }),
            Shows("review", "Review"),
            Shows("approve", "Approved"),
        ],
        Links = [new Link("if.yes", "review.input"), new Link("if.no", "approve.input")],
    };

    private static WidgetNode Shows(string id, string name) =>
        Node(id, "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2, Result = new ResultSettings { Name = name } };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Review");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData("0.05", "Review", "approve")]
    [InlineData("0.25", "Approved", "review")]
    public async Task Run_WithARunInput_TakesTheBranchItChooses(string margin, string result, string notTaken)
    {
        var events = await RunAsync(new RunRequestDto(Review, Inputs: new Dictionary<string, string> { ["margin"] = margin }));

        Assert.Equal(result, Assert.Single(events.OfType<ResultPublished>()).Title);
        Assert.Contains(events, runEvent => runEvent is WidgetSkipped { Kind: SkipKind.NotTaken } skipped && skipped.WidgetId == notTaken);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    public static TheoryData<string, Dictionary<string, string>> BadInputs => new()
    {
        { "not declared", new() { ["other"] = "1" } },
        { "invalid name", new() { ["1bad"] = "1" } },
        { "too long", new() { ["margin"] = new string('9', 4001) } },
        { "a reference", new() { ["margin"] = "$api:Key" } },
        { "too many", Enumerable.Range(0, 51).ToDictionary(i => $"n{i}", _ => "1") },
        { "twice ignoring case", new() { ["margin"] = "1", ["MARGIN"] = "2" } },
    };

    [Theory]
    [MemberData(nameof(BadInputs))]
    public async Task Run_BadRunInputs_Is400(string why, Dictionary<string, string> inputs)
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Review, Inputs: inputs), Ct);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, why);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("inputs", out _), why);
    }

    // R9.8, R9.9: a workflow reads the project's variable with no widget at all, before the workspace's of that name.
    [Fact]
    public async Task Run_ProjectVariable_IsReadBeforeTheWorkspaces()
    {
        await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Region", VariableKind.Static, "workspace"), Ct);
        var workflow = Review with { Widgets = [Node("say", "flowchemy.brief", new JsonObject { ["brief"] = "$var:Region" }) with { Version = 2 }], Links = [] };
        var before = await RunAsync(new RunRequestDto(workflow));

        var saved = await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/configuration", new ProjectConfiguration { Variables = [new("region", "project")] }, Ct);
        var after = await RunAsync(new RunRequestDto(workflow));

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(("workspace", "project"), (Text(before), Text(after)));

        static string? Text(List<RunEvent> events) => Assert.Single(events.OfType<ResultPublished>()).Value?.ToString();
    }

    // R9.11: only a value asked for as long text may be longer than 4,000 characters.
    [Theory]
    [InlineData("longText", HttpStatusCode.OK)]
    [InlineData("text", HttpStatusCode.BadRequest)]
    public async Task Run_AnswerOver4000Characters_OnlyForLongText(string type, HttpStatusCode status)
    {
        var rows = new JsonArray(new JsonObject { ["name"] = "Policy", ["type"] = type, ["from"] = "run" });
        var workflow = Review with { Widgets = [Node("start", "flowchemy.start", new JsonObject { ["rows"] = rows }) with { Version = 2 }], Links = [] };

        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(workflow, Inputs: new Dictionary<string, string> { ["Policy"] = new('a', 5_000) }), Ct);

        Assert.Equal(status, response.StatusCode);
    }

    [Fact]
    public async Task Run_RunInputsSignedOut_Is401()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync(RunPath(), new RunRequestDto(Review, Inputs: new Dictionary<string, string> { ["margin"] = "1" }), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Run_RunInputsToAnotherWorkspacesProject_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync(RunPath(), new RunRequestDto(Review, Inputs: new Dictionary<string, string> { ["margin"] = "1" }), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private async Task<List<RunEvent>> RunAsync(RunRequestDto request)
    {
        var response = await _client.PostAsJsonAsync(RunPath(), request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
