using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// One wording (R7.12, R7.13, DEC-146, demo step 4): one list of cases goes through the editor's own checks, which need no
/// server, through Check and through a refused run. All three say the same with the same code, at the same place.
/// </summary>
public sealed class OneWordingTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The cases: a name (<see cref="Of"/>), the code and the path in the file, as before the rules moved to Core, and what a click opens.</summary>
    public static TheoryData<string, string, string, string> Cases => new()
    {
        { "required", "FCH3004", "widgets[1].properties.url", "http url" },
        { "range", "FCH3003", "widgets[1].properties.maxRounds", "rep maxRounds" },
        { "unlinked", "FCH4006", "widgets[1]", "calc :tables" },
        { "key-in-text", "FCH3008", "widgets[1].properties.body", "http body" },
        { "key-in-table", "FCH3008", "widgets[1].properties.headers", "http headers" },
        { "no-name", "FCH3003", "widgets[1].properties.body", "http body" },
        { "store-in-text", "FCH3003", "widgets[1].properties.body", "http body" },
        { "no-variable", "FCH5004", "widgets[1].properties.body", "http body" },
        { "no-key", "FCH5005", "widgets[1].properties.authorization", "http authorization" },
        { "no-store", "FCH5013", "widgets[1].properties.store", "save store" },
        { "expression", "FCH3007", "widgets[1].properties.condition", "if condition" },
        { "types", "FCH4003", "links[0]", "calc :tables" },
        { "too-many", "FCH4004", "links[1].to", "if :input" },
        { "loop", "FCH4005", "links[0]", "b :input" },
        { "loop-in-frame", "FCH4005", "links[0]", "b :input" },
        { "loop-through-frame", "FCH4005", "links[0]", "b :input" },
        { "unknown-type", "FCH3001", "widgets[1].type", "x" },
        { "max-length", "FCH3003", "widgets[1].properties.title", "chart title" },
        { "file-type", "FCH3003", "widgets[1].properties.music", "audio music" },
        { "required-when", "FCH3004", "widgets[1].properties.entity", "extract entity" },
        { "required-unless", "FCH3004", "widgets[1].properties.store", "loader store" },
        { "one-of-first", "FCH3003", "widgets[1].properties.connection", "table connection" },
        { "one-of-second", "FCH3003", "widgets[1].properties.store", "table store" },
    };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "One wording");

        // A refused run stops at missing names first, so the cases about something else find the names they use.
        (await AssistantSeeds.EchoAsync(_client, "Echo", Ct)).EnsureSuccessStatusCode();
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, NeuRailAppFactory.Agent("Echo", "Echo", "echo"));
        (await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("Key", null, "made-up-value", "example.com"), Ct)).EnsureSuccessStatusCode();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ACase_SaysTheSameInTheEditorInCheckAndInARefusedRun(string name, string code, string path, string opens)
    {
        var workflow = Of(name);

        var check = Said((await CheckAsync(workflow)).Issues, name, code, opens);
        var refused = Said(await RefusedAsync(workflow), name, code, opens);
        var editor = (await EditorAsync(workflow)).Where(issue => issue.Code == code).ToList();

        // The code and the place in the file are the ones of before; the target is what a click opens.
        Assert.Equal((path, opens, IssueSeverity.Error), (check.Path, Opens(check), check.Severity));
        Assert.Equal(check, refused);
        Assert.Contains(check with { Path = null }, editor.Select(issue => issue with { Path = null }));
        Assert.Single(editor.Select(issue => (issue.Message, issue.Recommendation)).Distinct());
    }

    // Once in each list; two ways of which only one may be used say it once at each side.
    private static ValidationIssue Said(IEnumerable<ValidationIssue> issues, string name, string code, string opens)
    {
        var said = issues.Where(issue => issue.Code == code).ToList();
        Assert.Equal(name.StartsWith("one-of", StringComparison.Ordinal) ? 2 : 1, said.Count);
        return Assert.Single(said, issue => said.Count == 1 || Opens(issue) == opens);
    }

    private static string Opens(ValidationIssue issue) => issue.Target is not { } target ? string.Empty
        : target.Property is { } property ? $"{target.WidgetId} {property}"
        : target.Port is { } port ? $"{target.WidgetId} :{port}"
        : target.WidgetId ?? string.Empty;

    // The editor's own checks: only the catalog and the names come from the server, as when the page opens.
    private async Task<List<ValidationIssue>> EditorAsync(WorkflowDocument workflow)
    {
        var catalog = await _client.GetFromJsonAsync<WidgetDescriptor[]>("/api/v1/widgets", Ct);
        var model = new EditorModel(catalog!) { Names = WorkspaceNames.Of([], ["Key"], []) };
        model.Load(workflow);
        return [.. model.Nodes.SelectMany(model.IssuesOf)];
    }

    private async Task<CheckResultDto> CheckAsync(WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync(Url("check"), new CheckRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<IReadOnlyList<ValidationIssue>> RefusedAsync(WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync(Url("runs"), new RunRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        Assert.DoesNotContain(events, each => each is WidgetStarted);
        return Assert.IsType<RunCompleted>(events[^1]).Issues;
    }

    private string Url(string what) => $"/api/v1/projects/{_projectId}/workflows/main/{what}";

    private static WorkflowDocument Of(string name)
    {
        WidgetNode http(JsonObject properties) => Node("http", "flowchemy.http-request", properties);
        WidgetNode text(string id) => Node(id, "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2, Label = id.ToUpperInvariant() };
        (WidgetNode[] Widgets, Link[] Links, Frame[] Frames) made = name switch
        {
            "required" => ([http([])], [], []),
            // Until M36 the range was the LLM Chat's temperature, which is its agent's now (DEC-172).
            "range" => ([Node("rep", "flowchemy.repeat-until", new JsonObject { ["condition"] = "round >= 2", ["maxRounds"] = 99 }, version: 2)], [], []),
            // Until M37 the input was LLM Chat's prompt; the Hub that took its place requires no input (DEC-173).
            "unlinked" => ([Node("calc", "flowchemy.calculate")], [], []),
            "key-in-text" => ([http(new JsonObject { ["url"] = "https://example.com", ["body"] = "$api:Key" })], [], []),
            "key-in-table" => ([http(new JsonObject { ["url"] = "https://example.com", ["headers"] = new JsonObject { ["X"] = "$api:Key" } })], [], []),
            "no-name" => ([http(new JsonObject { ["url"] = "https://example.com", ["body"] = "Hello $var:" })], [], []),
            "store-in-text" => ([http(new JsonObject { ["url"] = "https://example.com", ["body"] = "$store:Docs" })], [], []),
            "no-variable" => ([http(new JsonObject { ["url"] = "https://example.com", ["body"] = "$var:Nobody" })], [], []),
            "no-key" => ([http(new JsonObject { ["url"] = "https://example.com", ["authorization"] = "Bearer $api:Missing" })], [], []),
            "no-store" => ([Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Gone" })], [new("in.text", "save.text")], []),
            "expression" => ([Node("if", "flowchemy.if-else", new JsonObject { ["condition"] = "1 +" })], [new("in.text", "if.input")], []),
            "types" => ([Node("calc", "flowchemy.calculate")], [new("in.text", "calc.tables")], []),
            "too-many" => ([Node("if", "flowchemy.if-else", new JsonObject { ["condition"] = "true" }), text("a")], [new("in.text", "if.input"), new("a.prompt", "if.input")], []),
            "loop" => ([text("a"), text("b")], [new("a.prompt", "b.input"), new("b.prompt", "a.input")], []),
            "loop-in-frame" => ([text("a"), text("b"), Node("each", "flowchemy.for-each")],
                [new("a.prompt", "b.input"), new("b.prompt", "a.input"), new("in.text", "each.list"), new("b.prompt", "each.result")], [Around("each", "a", "b")]),
            "loop-through-frame" => ([text("a"), text("b"), Node("each", "flowchemy.for-each")],
                [new("each.results", "b.input"), new("b.prompt", "a.input"), new("in.text", "each.list"), new("a.prompt", "each.result")], [Around("each", "a")]),
            "max-length" => ([Node("chart", "flowchemy.chart", new JsonObject { ["title"] = new string('t', 201) })], [], []),
            "file-type" => ([Node("audio", "flowchemy.audio-narration", new JsonObject { ["music"] = "song.ogg" })], [], []),
            "required-when" => ([Node("extract", "flowchemy.extract", new JsonObject { ["agent"] = "Echo", ["rowPer"] = "entity", ["fields"] = new JsonObject { ["amount"] = "number" } }, version: 2)], [], []),

            // Until M36 this was the LLM Chat's model, required unless it named an assistant.
            "required-unless" => ([Node("loader", "flowchemy.data-source", [])], [], []),
            "one-of-first" or "one-of-second" => ([Node("table", "flowchemy.data-table", new JsonObject { ["connection"] = "Echo", ["store"] = "Data" })], [], []),
            _ => ([Node("x", "flowchemy.nope")], [], []),
        };
        return new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Node("in", "flowchemy.start", new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Text", ["value"] = "Hi" }) }) with { Version = 2 }, .. made.Widgets],
            Links = made.Links,
            Frames = made.Frames,
        };
    }

    private static Frame Around(string owner, params string[] members) =>
        new() { Id = "frame-1", Owner = owner, Position = new Position(0, 0), Size = new CanvasSize(800, 600), Widgets = members };
}
