using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Extensions.DependencyInjection;
using ToolLanguage = NeuRail.Web.Client.Api.ToolLanguage;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The Claude demo (<see cref="ClaudeDemo"/>, <c>docs/help/claude-demo.md</c>) as far as it goes without a key: its
/// project imports, each workflow passes Check, and each runs to its end through the real Claude credential against a
/// server that speaks Claude's format (<see cref="PretendClaude"/>). The run with a real key is the owner's.
/// </summary>
public sealed class ClaudeDemoTests : IAsyncLifetime
{
    // Made up for these tests: the one place a key goes is the credential.
    private const string MadeUpKey = "made-up-key-of-the-demo-credential";
    private const string Folder = "/demo";
    private readonly FakeToolbox _ran = new();
    private readonly NeuRailAppFactory _factory;
    private PretendClaude _claude = null!;
    private HttpClient _client = null!;
    private ImportResultDto _imported = null!;

    public ClaudeDemoTests() => _factory = new()
    {
        ToolsEnabled = true,
        AllowPrivateNetworks = true,
        // The scripts themselves were tried with PowerShell by hand; here the tools answer what the scripts print.
        ExtraServices = services => services.AddSingleton<IToolRunner>(_ran),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid ProjectId => _imported.Project!.Id;

    // What the walkthrough has the owner do by hand, in its order: the credential with their key, the two tools, the import.
    public async ValueTask InitializeAsync()
    {
        _claude = await PretendClaude.StartAsync(Ct);
        _ran.OnRun = request => FakeToolbox.Gives(request.Tool.Name == "find_order"
            ? "Order 1042 for Mara Lindqvist: 3 oak shelves. LATE: new date 2026-12-29."
            : $"The note is added to order {request.Inputs["number"]}.");
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        Assert.Equal(HttpStatusCode.Created, (await AssistantSeeds.ClaudeAsync(_client, ClaudeDemo.AssistantName, Ct, _claude.BaseUrl, MadeUpKey)).StatusCode);
        var tools = new List<ToolDto>();
        foreach (var tool in ClaudeDemo.Tools(Folder))
        {
            var input = new ToolInputDto(
                tool.Name, tool.Description, ToolLanguage.PowerShell, tool.Script,
                [.. tool.Inputs.Select(each => new ToolPortDto(each.Name, each.Description))], [new ToolPortDto(ClaudeDemo.Tool.Output)])
            {
                OnlyReads = tool.OnlyReads,
            };
            var response = await _client.PostAsJsonAsync("api/v1/tools", input, Ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            tools.Add((await response.Content.ReadFromJsonAsync<ToolDto>(JsonSerializerOptions.Web, Ct))!);
        }

        _imported = await ImportAsync(_client);
        // The first run of a project asks its starter to read and confirm the tools' scripts.
        if (_imported.Project is { } project)
        {
            await _client.PostAsJsonAsync($"api/v1/projects/{project.Id}/tool-confirmations", new ToolConfirmationDto([.. tools.Select(tool => new ToolConfirmationItemDto(tool.Id, tool.ScriptHash))]), Ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _claude.DisposeAsync();
    }

    private static async Task<ImportResultDto> ImportAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(ClaudeDemo.Files(Folder)[ClaudeDemo.ProjectFile]), Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ImportResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private static WorkflowDocument Workflow(string id) => ClaudeDemo.Project().Workflows.Single(workflow => workflow.Id == id);

    private Task<LiveRun> RunAsync(string workflow) =>
        LiveRun.StartAsync(_client, $"api/v1/projects/{ProjectId}/workflows/{workflow}/runs", new RunRequestDto(Workflow(workflow)), Ct);

    private static string Published(LiveRun run) => Assert.IsType<JsonElement>(Assert.Single(run.Seen.OfType<ResultPublished>()).Value).GetString()!;

    [Fact]
    public void Files_HoldNoKey_AndNameTheOnePlaceForIt()
    {
        var files = ClaudeDemo.Files(Folder);

        Assert.Equal(["README.md", ClaudeDemo.ProjectFile, ClaudeDemo.NotesFile, "tools/add_note.ps1", "tools/find_order.ps1"], files.Keys.Order(StringComparer.Ordinal));
        // A key starts with sk-: as a word's start, so the type id flowchemy.ask-agent isn't taken for one.
        Assert.All(files.Values, text => Assert.DoesNotMatch(@"(?i)(?<![a-z0-9])sk-", text));
        Assert.All(files.Values, text => Assert.DoesNotContain("apiKey", text, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ClaudeDemo.KeyPlaceholder, files["README.md"], StringComparison.Ordinal);
        // Its agents name the assistant, which holds the key's credential; no widget names a connection of its own.
        Assert.Contains($"\"assistant\": \"{ClaudeDemo.AssistantName}\"", files[ClaudeDemo.ProjectFile], StringComparison.Ordinal);
        Assert.DoesNotContain("\"credential\"", files[ClaudeDemo.ProjectFile], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("C:/Users/O'Brien/demo", "O''Brien")]
    [InlineData("C:/Users/O\u2019Brien/demo", "O\u2019\u2019Brien")]
    [InlineData("C:/Users/\u2018x\u201A\u201B/demo", "\u2018\u2018x\u201A\u201A\u201B\u201B")]
    public void Tools_FolderWithAQuoteInItsName_StaysOneTextInTheScript(string folder, string expected)
    {
        // Audit, Iteration 8: PowerShell ends a single-quoted text at a curly quote too.
        var script = ClaudeDemo.Tools(folder).Single(tool => tool.Name == "add_note").Script;

        Assert.Contains(expected, script, StringComparison.Ordinal);
    }

    [Fact]
    public void Import_AfterTheCredentialAndTheTools_BringsTheProjectWithNothingToSay()
    {
        Assert.True(_imported.Project is not null, string.Join(" | ", _imported.Issues.Select(issue => $"{issue.Severity} {issue.Code} {issue.Path}: {issue.Message}")));
        Assert.Empty(_imported.Issues);
        Assert.Equal("Claude demo", _imported.Project.Name);
    }

    [Fact]
    public async Task Import_BeforeTheCredentialAndTheTools_NamesWhatIsMissingAndWaits()
    {
        // The walkthrough says so: make the credential and the tools first, or the import asks before it goes on.
        var elsewhere = await _factory.SignedInClientAsync("bob@neurail.test");

        var imported = await ImportAsync(elsewhere);

        Assert.Null(imported.Project);
        // The file's agents name the assistant: until M36 its widgets named it as a credential (FCH5001).
        Assert.Equal([IssueCodes.AssistantNotFound, IssueCodes.ToolNotFound], imported.Issues.Select(issue => issue.Code).Distinct().Order());
        Assert.All(imported.Issues, issue => Assert.Equal(IssueSeverity.Warning, issue.Severity));
    }

    [Theory]
    [InlineData(ClaudeDemo.ChatWorkflow)]
    [InlineData(ClaudeDemo.AgentWorkflow)]
    [InlineData(ClaudeDemo.LeadWorkflow)]
    public async Task Check_EachWorkflow_FindsNoErrorAndNoWarning(string workflow)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{ProjectId}/workflows/{workflow}/check", new CheckRequestDto(Workflow(workflow)), Ct);

        var result = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(result.Issues, issue => issue.Severity is IssueSeverity.Error or IssueSeverity.Warning);
    }

    [Fact]
    public async Task Chat_RunsOnClaudesFormat_WithTheCredentialsKeyAndItsTokens()
    {
        await using var run = await RunAsync(ClaudeDemo.ChatWorkflow);

        var ended = await run.CompletedAsync();

        Assert.Equal(RunStatus.Succeeded, ended.Status);
        Assert.StartsWith("Pretend Claude answers: In two sentences", Published(run), StringComparison.Ordinal);
        Assert.Equal(new ModelUsage(40, 9), run.Seen.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "claude").Usage);
        var request = Assert.Single(_claude.Requests);
        Assert.Equal((MadeUpKey, ClaudeDemo.Model), (request.Key, (string?)request.Body["model"]));
    }

    [Fact]
    public async Task Agent_LooksUpWithoutAsking_AndWritesTheNoteOnlyAfterAllow()
    {
        await using var run = await RunAsync(ClaudeDemo.AgentWorkflow);

        var asked = await run.NextAsync<ApprovalRequested>();
        var ranBefore = _ran.Ran.Select(request => request.Tool.Name).ToList();
        var answered = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/approvals/{asked.Id}", new ApprovalAnswerDto(true), Ct);
        var ended = await run.CompletedAsync();

        Assert.Equal(["find_order"], ranBefore);
        Assert.Equal(("agent", "add_note", "1042"), (asked.WidgetId, asked.Name, asked.Inputs["number"]));
        Assert.Equal(HttpStatusCode.NoContent, answered.StatusCode);
        Assert.Equal(RunStatus.Succeeded, ended.Status);
        Assert.Equal(["find_order", "add_note"], _ran.Ran.Select(request => request.Tool.Name));
        Assert.Equal(asked.Inputs, _ran.Ran[^1].Inputs);
        Assert.StartsWith("Pretend Claude answers from 2 result(s): The note is added to order 1042.", Published(run), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lead_GivesEachHelperItsTask_AndTheNoteWriterAsksBeforeItWrites()
    {
        await using var run = await RunAsync(ClaudeDemo.LeadWorkflow);

        var asked = await run.NextAsync<ApprovalRequested>();
        await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/approvals/{asked.Id}", new ApprovalAnswerDto(true), Ct);
        var ended = await run.CompletedAsync();

        Assert.Equal(("writer", "add_note"), (asked.WidgetId, asked.Name));
        Assert.Equal(RunStatus.Succeeded, ended.Status);
        // Who did what: the lead gave a task to each helper, and each helper used its own tool.
        Assert.Equal(["order_clerk", "note_writer"], run.Seen.OfType<ToolCallReported>().Where(call => call.WidgetId == "lead").Select(call => call.Call.Tool).Distinct());
        Assert.Equal(["find_order"], run.Seen.OfType<ToolCallReported>().Where(call => call.WidgetId == "clerk").Select(call => call.Call.Tool).Distinct());
        Assert.Equal(["add_note"], run.Seen.OfType<ToolCallReported>().Where(call => call.WidgetId == "writer").Select(call => call.Call.Tool).Distinct());
        Assert.Equal(["find_order", "add_note"], _ran.Ran.Select(request => request.Tool.Name));
        Assert.All(_claude.Requests, request => Assert.Equal(MadeUpKey, request.Key));
    }
}
