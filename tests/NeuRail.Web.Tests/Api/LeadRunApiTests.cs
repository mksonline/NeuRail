using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Sensitivity = NeuRail.Core.Data.Sensitivity;
using ToolLanguage = NeuRail.Web.Client.Api.ToolLanguage;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A Lead Agent's run through the server (R7.10, R7.11, DEC-145): the question carries the helper's id and only the person
/// who started the run answers it, Confidential text in one helper counts for all of them, and Check counts the calls.
/// </summary>
public sealed class LeadRunApiTests : IAsyncLifetime
{
    private readonly ScriptedChatClient _model = new();
    private readonly FakeToolbox _ran = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;
    private Guid _projectId;

    public LeadRunApiTests() => _factory = new() { ToolsEnabled = true, ChatClients = _model, ExtraServices = services => services.AddSingleton<IToolRunner>(_ran) };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Teams");
        await AssistantSeeds.EchoAsync(_client, "Local", Ct);
        await AssistantSeeds.OpenAiAsync(_client, "Hosted", "sk-test-0000", Ct);
        await AddToolAsync("find_order", onlyReads: true);
        await AddToolAsync("add_note", onlyReads: false);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // The lead asks the clerk, the clerk looks it up; the lead asks the writer, the writer asks for add_note.
    private void Script() => _model
        .Calls(("order_clerk", With("task", "Order 7?"))).Calls(("find_order", With("text", "7"))).Says("Zebediah's order is late.")
        .Calls(("note_writer", With("task", "Note that Zebediah's order is late"))).Calls(("add_note", With("text", "Zebediah: late"))).Says("Noted.")
        .Says("Late, and noted.");

    private static Dictionary<string, object?> With(string name, string value) => new() { [name] = value };

    private static WorkflowDocument Team(string lead = "Local", string clerk = "Local", string writer = "Local", string? confidentialInto = null)
    {
        static JsonObject Model(string credential, JsonObject? more = null)
        {
            var properties = more ?? [];
            properties["credential"] = credential;
            properties["model"] = "scripted";
            return properties;
        }

        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                Node("ask", "flowchemy.text-input", new JsonObject { ["value"] = "Look up order 7 and note its status" }),
                Node("lead", "flowchemy.lead-agent", Model(lead)) with { Label = "Lead" },
                Node("clerk", "flowchemy.agent", Model(clerk, new JsonObject { ["purpose"] = "Finds an order", ["tools"] = new JsonArray("find_order") })) with { Label = "Order clerk" },
                Node("writer", "flowchemy.agent", Model(writer, new JsonObject { ["purpose"] = "Writes a note", ["tools"] = new JsonArray("add_note") })) with { Label = "Note writer" },
            ],
            Links =
            [
                new Link("ask.text", "lead.task"),
                new Link("lead.toHelpers", "clerk.question"), new Link("clerk.answer", "lead.fromHelpers"),
                new Link("lead.toHelpers", "writer.question"), new Link("writer.answer", "lead.fromHelpers"),
            ],
            Frames = [new Frame { Id = "team", Owner = "lead", Position = new Position(0, 0), Size = new CanvasSize(720, 384), Widgets = ["clerk", "writer"] }],
        };
        return confidentialInto is null ? workflow : workflow with
        {
            Widgets = [.. workflow.Widgets, Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" })],
            Links = [.. workflow.Links, new Link("loader.documents", $"{confidentialInto}.context")],
        };
    }

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private Task<HttpResponseMessage> AnswerAsync(HttpClient client, string runId, string id, bool allow) =>
        client.PostAsJsonAsync($"api/v1/runs/{runId}/approvals/{id}", new ApprovalAnswerDto(allow), Ct);

    [Fact]
    public async Task Run_HelperAsks_UnderItsOwnIdAndOnlyTheStarterAnswers()
    {
        Script();
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(Team()), Ct);

        var asked = await run.NextAsync<ApprovalRequested>();
        var stranger = await _factory.SignedInClientAsync("bob@neurail.test");
        var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cat@neurail.test");

        Assert.Equal(("writer", "add_note", 1), (asked.WidgetId, asked.Name, asked.Item));
        Assert.Equal(HttpStatusCode.NotFound, (await AnswerAsync(stranger, run.RunId, asked.Id, true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AnswerAsync(colleague, run.RunId, asked.Id, true)).StatusCode);
        Assert.Equal("find_order", Assert.Single(_ran.Ran).Tool.Name);

        Assert.Equal(HttpStatusCode.NoContent, (await AnswerAsync(_client, run.RunId, asked.Id, true)).StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
        Assert.Equal(["find_order", "add_note"], _ran.Ran.Select(ran => ran.Tool.Name));
        Assert.Equal(["clerk", "writer"], run.Seen.OfType<IterationStarted>().Select(item => item.WidgetId));
    }

    [Fact]
    public async Task Run_ConfidentialTextInOneHelper_IsMaskedInEveryStoredCallLineFromThereOn()
    {
        await CreateSecretStoreAsync();
        Script();
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(Team(confidentialInto: "clerk")), Ct);
        await AnswerAsync(_client, run.RunId, (await run.NextAsync<ApprovalRequested>()).Id, true);
        await run.EndAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var stored = JsonSerializer.Deserialize<List<RunEvent>>(
            (await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Runs.IgnoreQueryFilters().AsNoTracking().SingleAsync(Ct)).Events, JsonSerializerOptions.Web)!;

        var calls = stored.OfType<ToolCallReported>().ToList();
        Assert.Equal(8, calls.Count);
        Assert.DoesNotContain(calls, call => $"{string.Join(' ', call.Call.Inputs.Values)} {call.Call.Result}".Contains("Zebediah", StringComparison.Ordinal));
        Assert.Equal(["clerk", "writer"], stored.OfType<IterationStarted>().Select(item => item.WidgetId));
    }

    [Theory]
    [InlineData("Hosted", "Local", "Local", "lead")]
    [InlineData("Local", "Local", "Hosted", "writer")]
    [InlineData("Local", "Hosted", "Local", "clerk")]
    public async Task Run_ConfidentialTextInOneHelper_RefusesAnOutsideModelOnAnyOfThem(string lead, string clerk, string writer, string outside)
    {
        await CreateSecretStoreAsync();
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(Team(lead, clerk, writer, confidentialInto: "clerk")), Ct);

        var completed = await run.NextAsync<RunCompleted>();

        Assert.Equal(RunStatus.Failed, completed.Status);
        // Said where the agent is named: on the lead itself, and for a helper on the Agent card its Hub got (DEC-173).
        var named = outside == "lead" ? "lead" : $"{outside}-agent";
        Assert.Contains(completed.Issues, issue => issue.Code == IssueCodes.ConfidentialToExternal && issue.Target?.WidgetId == named && issue.Path!.EndsWith(".properties.agent", StringComparison.Ordinal));
        Assert.Empty(_model.Requests);
    }

    [Theory]
    [InlineData("Local", "Local", "Local", 0)]
    [InlineData("Hosted", "Local", "Local", 21)]
    [InlineData("Local", "Hosted", "Local", 20)]
    [InlineData("Local", "Hosted", "Hosted", 20)]
    [InlineData("Hosted", "Hosted", "Hosted", 41)]
    public async Task Check_ALeadAndItsHelpers_CountTheLeadsBudgetOnce(string lead, string clerk, string writer, int outside)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(Team(lead, clerk, writer)), Ct);

        var estimate = (await response.Content.ReadFromJsonAsync<CheckResultDto>(Ct))!.Estimate;

        // 20 steps: the lead asks its model once per step and once more, and the helpers at most 20 times together.
        Assert.Equal((41, outside, 100_000), (estimate.ModelCalls, estimate.ExternalCalls, estimate.OutputTokens));
    }

    [Fact]
    public async Task Check_AHelperWithoutItsLink_NamesTheHelper()
    {
        var team = Team();
        var response = await _client.PostAsJsonAsync(
            $"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(team with { Links = [.. team.Links.Where(link => link.From != "writer.answer")] }), Ct);

        var issue = Assert.Single((await response.Content.ReadFromJsonAsync<CheckResultDto>(Ct))!.Issues, each => each.Code == IssueCodes.InvalidFrame);

        Assert.Equal(("writer", "Note writer can't give its answer to Lead."), (issue.Target?.WidgetId, issue.Message));
    }

    private async Task CreateSecretStoreAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("Secret", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Confidential), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var store = (await response.Content.ReadFromJsonAsync<DocumentStoreDto>(Ct))!;
        var upload = await _client.PostAsync($"api/v1/document-stores/{store.Id}/files", FileApiTests.Upload("orders.md", "Zebediah ordered 7."u8.ToArray()), Ct);
        Assert.True(upload.IsSuccessStatusCode);
    }

    private async Task AddToolAsync(string name, bool onlyReads)
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/tools", new ToolInputDto(name, $"Does {name}", ToolLanguage.Python, "print(1)", [new ToolPortDto("text", null)], [new ToolPortDto("result", null)]) { OnlyReads = onlyReads }, Ct);
        var tool = (await response.Content.ReadFromJsonAsync<ToolDto>(Ct))!;
        await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);
    }
}
