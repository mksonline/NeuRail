using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A project's agents and workflows through the server (R10.6 to R10.8, DEC-172): agents are stored in the project's
/// Configuration and checked there; a widget's agent must be the project's; the agents an upgrade makes are shown on
/// open and stored on Save, never taken from a request; and a project has more than one workflow.
/// </summary>
public sealed class ProjectAgentsApiTests : IAsyncLifetime
{
    private static readonly AgentDefinition Analyst = new()
    {
        Name = "Analyst",
        Purpose = "Reads the numbers",
        Assistant = "Local",
        Model = "echo",
        Role = "critic",
        RoleDials = new Dictionary<string, string> { ["harshness"] = "4" },
        Instructions = "Cite the table.",
        Temperature = 0.2,
        MaxOutputTokens = 800,
        MaxSteps = 5,
        MaxTokens = 20_000,
        AskBeforeEveryCall = true,
    };

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 256 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The sample as it was saved before agents: LLM Chat holds its own connection, model and temperature.
    private static WorkflowDocument OldHello { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.BeforeIteration10[0])).Project!.Workflows[0];

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Agents");
        (await AssistantSeeds.EchoAsync(_client, "Local", Ct)).EnsureSuccessStatusCode();
        (await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct)).EnsureSuccessStatusCode();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Configure_Agents_AreStoredCleanAndComeBackWithTheProject()
    {
        var sent = Analyst with { Purpose = " Reads the numbers ", Model = " echo ", Tools = [] };

        var response = await ConfigureAsync(new ProjectConfiguration { WidgetTimeoutSeconds = 45, Agents = [sent, new AgentDefinition { Name = "Writer", Assistant = "Local", RoleDials = new Dictionary<string, string> { ["x"] = "1" } }] });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = (await ProjectAsync()).Configuration!;
        Assert.Equal(45, stored.WidgetTimeoutSeconds);
        Assert.Equal(2, stored.Agents!.Count);
        Assert.True(stored.Agents[0].SameWorkAs(Analyst));
        Assert.Equal(("Reads the numbers", "echo", null, true), (stored.Agents[0].Purpose, stored.Agents[0].Model, stored.Agents[0].Tools, stored.Agents[0].AskBeforeEveryCall));
        // Dials belong to a role: without one they are dropped.
        Assert.Equal(new AgentDefinition { Name = "Writer", Assistant = "Local" }, stored.Agents[1]);
    }

    public static TheoryData<string, string> BadAgents => new()
    {
        { "[null]", "Each agent needs a name." },
        { """[{ "name": "A" }, { "name": "a" }]""", "two agents named" },
        { """[{ "name": "A", "role": "wizard" }]""", "isn't a role" },
        { """[{ "name": "A", "instructions": "Use sk-abcdefghijklmnopqrstuvwx." }]""", "look as if they hold a secret" },
        { """[{ "name": "A", "temperature": 3 }]""", "from 0 to 2" },
        { """[{ "name": "A", "maxSteps": 51 }]""", "from 1 to 50 steps" },
        { """[{ "name": "A", "tools": ["t", "T"] }]""", "lists a tool twice" },
    };

    [Theory]
    [MemberData(nameof(BadAgents))]
    public async Task Configure_AgentThatBreaksARule_Is400AtAgentsAndStoresNothing(string agents, string says)
    {
        using var body = new StringContent($$"""{ "agents": {{agents}} }""", System.Text.Encoding.UTF8, "application/json");
        var response = await _client.PutAsync($"api/v1/projects/{_projectId}/configuration", body, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Contains(says, errors.GetProperty("agents")[0].GetString(), StringComparison.Ordinal);
        Assert.Null((await ProjectAsync()).Configuration);
    }

    [Fact]
    public async Task Configure_AgentWithoutItsName_Is400AndStoresNothing()
    {
        // The name is a required member: the body is refused as it is read, before any rule looks at it.
        using var body = new StringContent("""{ "agents": [{ "assistant": "Local" }] }""", System.Text.Encoding.UTF8, "application/json");
        var response = await _client.PutAsync($"api/v1/projects/{_projectId}/configuration", body, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null((await ProjectAsync()).Configuration);
    }

    [Fact]
    public async Task Configure_MoreAgentsThanAProjectHolds_Is400()
    {
        var many = Enumerable.Range(0, AgentDefinition.MaxPerProject + 1).Select(i => new AgentDefinition { Name = $"A{i}" }).ToList();

        var response = await ConfigureAsync(new ProjectConfiguration { Agents = many });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("at most 200 agents", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Configure_AgentsOfAnotherWorkspacesProject_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PutAsJsonAsync($"api/v1/projects/{_projectId}/configuration", new ProjectConfiguration { Agents = [Analyst] }, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await ProjectAsync()).Configuration);
    }

    [Fact]
    public async Task Run_WidgetNamesAnAgentOfTheProject_AnswersThroughItsAssistantRoleAndInstructions()
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst with { AskBeforeEveryCall = false });

        var events = await RunAsync(Asking("Analyst"));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.StartsWith("ECHO:", Assert.Single(events.OfType<WidgetSucceeded>(), step => step.WidgetId == "llm").Outputs.Single(output => output.PortId == "answer").Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Ghost", "The project has no agent named \"Ghost\".")]
    [InlineData("Idle", "The agent \"Idle\" has no assistant.")]
    public async Task CheckAndRun_AgentTheProjectLacksOrWithoutAnAssistant_StopWithFch5016AtTheProperty(string agent, string message)
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst, new AgentDefinition { Name = "Idle" });

        var check = Assert.Single((await CheckAsync(Asking(agent))).Issues, issue => issue.Code == IssueCodes.AgentNotFound);
        var events = await RunAsync(Asking(agent));

        Assert.Equal((message, IssueSeverity.Error, "widgets[1].properties.agent", "card", "agent"), (check.Message, check.Severity, check.Path, check.Target?.WidgetId, check.Target?.Property));
        Assert.DoesNotContain(events, each => each is WidgetStarted);
        Assert.Equal(check, Assert.Single(Assert.IsType<RunCompleted>(events[^1]).Issues, issue => issue.Code == IssueCodes.AgentNotFound));
    }

    [Fact]
    public async Task Run_AnAgentInTheRequest_IsNotTaken()
    {
        // A request brings a document, never an agent: whatever the body adds beside it, the project's agents count.
        var body = JsonSerializer.SerializeToNode(new RunRequestDto(Asking("Smuggled")), JsonSerializerOptions.Web)!.AsObject();
        body["agents"] = JsonSerializer.SerializeToNode(new[] { Analyst with { Name = "Smuggled" } }, JsonSerializerOptions.Web);
        body["configuration"] = new JsonObject { ["agents"] = body["agents"]!.DeepClone() };

        var events = await ReadAsync(await _client.PostAsJsonAsync(Path("runs"), body, Ct));

        Assert.DoesNotContain(events, each => each is WidgetStarted);
        Assert.Contains(Assert.IsType<RunCompleted>(events[^1]).Issues, issue => issue.Code == IssueCodes.AgentNotFound);
    }

    [Fact]
    public async Task Check_AgentsAssistantThatIsNotThere_IsAnErrorAtTheAgentProperty()
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst with { Assistant = "Nowhere" });

        var issue = Assert.Single((await CheckAsync(Asking("Analyst"))).Issues, issue => issue.Code == IssueCodes.AssistantNotFound);

        Assert.Equal(("This workspace has no assistant named \"Nowhere\".", "widgets[1].properties.agent", IssueSeverity.Error), (issue.Message, issue.Path, issue.Severity));
    }

    [Fact]
    public async Task Run_AgentsAssistantNotInTheProjectsList_FailsWithFch5007()
    {
        (await ConfigureAsync(new ProjectConfiguration { Assistants = ["Local Ollama"], Agents = [Analyst] })).EnsureSuccessStatusCode();

        var events = await RunAsync(Asking("Analyst"));

        var issue = Assert.Single(Assert.IsType<RunCompleted>(events[^1]).Issues);
        Assert.Equal((IssueCodes.NotAllowedInProject, "widgets[1].properties.agent"), (issue.Code, issue.Path));
        Assert.DoesNotContain(events, each => each is WidgetStarted);
    }

    [Fact]
    public async Task Open_WorkflowSavedBeforeAgents_ShowsTheAgentTheUpgradeMadeAndStoresNothing()
    {
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(OldHello));

        var opened = await WorkflowAsync();

        var made = Assert.Single(opened.Agents);
        Assert.Equal(new AgentDefinition { Name = "LLM Chat", Assistant = "Local Ollama", Model = "llama3.2", Temperature = 0.7 }, made);
        // The LLM Chat is a Hub since M37 (DEC-173), and the Agent card beside it names the agent the upgrade made.
        var llm = opened.Document.Widgets.Single(node => node.Id == "llm");
        var card = opened.Document.Widgets.Single(node => node.Id == "llm-agent");
        Assert.Equal(("flowchemy.hub", 1, 0), (llm.Type, llm.Version, llm.Properties?.Count ?? 0));
        Assert.Equal(("flowchemy.agent", 2, "LLM Chat", 1), (card.Type, card.Version, card.Properties!["agent"]!.GetValue<string>(), card.Properties.Count));
        Assert.Contains(new Link("llm-agent.out", "llm.agent"), opened.Document.Links);
        Assert.Contains(new Link("greeting.prompt", "llm.brief"), opened.Document.Links);
        Assert.Contains(opened.Upgrades, note => note.Target?.WidgetId == "llm" && note.Code == IssueCodes.WidgetMigrated);
        Assert.Null((await ProjectAsync()).Configuration);
        Assert.Contains("\"credential\"", await StoredAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAndRun_OpenedUpgradedWorkflowBeforeSave_UseTheMadeAgent()
    {
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(OldHello));
        var opened = await WorkflowAsync();

        var check = await CheckAsync(opened.Document);
        var events = await RunAsync(opened.Document);

        Assert.DoesNotContain(check.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Null((await ProjectAsync()).Configuration);
    }

    [Fact]
    public async Task Run_DocumentInTheOldFormPosted_IsUpgradedWithItsOwnAgent()
    {
        var events = await RunAsync(OldHello);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Equal(["name", "greeting", "llm-agent", "llm"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
    }

    [Fact]
    public async Task Save_OpenedUpgradedWorkflow_StoresTheMadeAgentBesideTheProjectsOwn()
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst);
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(OldHello));
        var opened = await WorkflowAsync();

        var saved = await _client.PutAsJsonAsync(Path(string.Empty).TrimEnd('/'), new WorkflowSaveDto(opened.Version, opened.Document), Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["Analyst", "LLM Chat"], (await ProjectAsync()).Configuration!.Agents!.Select(agent => agent.Name));
        var again = await WorkflowAsync();
        Assert.Empty(again.Agents);
        Assert.Empty(again.Upgrades);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>((await RunAsync(again.Document))[^1]).Status);
    }

    [Fact]
    public async Task Save_UpgradedWorkflowThatNoLongerNamesTheMadeAgent_StoresNoAgent()
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst);
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(OldHello));
        var opened = await WorkflowAsync();
        var repointed = opened.Document with
        {
            Widgets = [.. opened.Document.Widgets.Select(node => node.Id == "llm-agent" ? node with { Properties = new JsonObject { ["agent"] = "Analyst" } } : node)],
        };

        var saved = await _client.PutAsJsonAsync(Path(string.Empty).TrimEnd('/'), new WorkflowSaveDto(opened.Version, repointed), Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["Analyst"], (await ProjectAsync()).Configuration!.Agents!.Select(agent => agent.Name));
    }

    [Fact]
    public async Task Save_MadeAgentsThatDontFitTheConfiguration_Is400AtTheDocumentAndStoresNothing()
    {
        var long1 = new string('a', AgentDefinition.MaxInstructionsLength);
        await NeuRailAppFactory.SetAgentsAsync(
            _client, _projectId, [.. Enumerable.Range(1, 3).Select(i => new AgentDefinition { Name = $"Big {i}", Assistant = "Local", Instructions = long1 })]);
        var old = OldHello with
        {
            Widgets = [.. OldHello.Widgets.Select(node => node.Id == "llm"
                ? node with { Properties = new JsonObject { ["credential"] = "Local Ollama", ["model"] = "llama3.2", ["systemPrompt"] = new string('b', 5000) } }
                : node)],
        };
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(old));
        var opened = await WorkflowAsync();

        var saved = await _client.PutAsJsonAsync(Path(string.Empty).TrimEnd('/'), new WorkflowSaveDto(opened.Version, opened.Document), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, saved.StatusCode);
        Assert.Contains("don't fit into the project's configuration", (await saved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").GetProperty("document")[0].GetString(), StringComparison.Ordinal);
        Assert.Equal(3, (await ProjectAsync()).Configuration!.Agents!.Count);
        Assert.Equal(opened.Version, (await WorkflowAsync()).Version);
    }

    [Fact]
    public async Task Import_FileSavedBeforeAgents_StoresTheMadeAgentWithTheProject_AndExportCarriesItWithNoSecret()
    {
        var response = await _client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(Fixtures.Read(Fixtures.BeforeIteration10[0]), true), Ct);
        var imported = (await response.Content.ReadFromJsonAsync<ImportResultDto>(JsonSerializerOptions.Web, Ct))!.Project!;

        var export = await _client.GetStringAsync($"api/v1/projects/{imported.Id}/export", Ct);

        Assert.Equal("LLM Chat", Assert.Single(imported.Configuration!.Agents!).Name);
        var agent = JsonNode.Parse(export)!["configuration"]!["agents"]![0]!;
        Assert.Equal(("LLM Chat", "Local Ollama", "llama3.2"), ((string?)agent["name"], (string?)agent["assistant"], (string?)agent["model"]));
        Assert.DoesNotContain("apiKey", export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"credential\"", export, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("Finds an order", 0)]
    public async Task Check_HelperWhoseAgentSaysNotWhatItIsFor_WarnsAtTheHelpersAgent(string? purpose, int warnings)
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst with { AskBeforeEveryCall = false }, new AgentDefinition { Name = "Clerk", Assistant = "Local", Purpose = purpose });
        var team = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                Start("Look up order 7"),
                Node("lead", "flowchemy.lead-agent", new JsonObject { ["agent"] = "Analyst" }, version: 2) with { Label = "Lead" },
                Node("clerk", "flowchemy.hub") with { Label = "Order clerk" },
                Node("card", "flowchemy.agent", new JsonObject { ["agent"] = "Clerk" }, version: 2),
            ],
            Links = [new Link("in.text", "lead.task"), new Link("lead.toHelpers", "clerk.brief"), new Link("clerk.answer", "lead.fromHelpers"), new Link("card.out", "clerk.agent")],
            Frames = [new Frame { Id = "team", Owner = "lead", Position = new Position(0, 0), Size = new CanvasSize(720, 384), Widgets = ["clerk"] }],
        };

        var said = (await CheckAsync(team)).Issues.Where(issue => issue.Code == IssueCodes.InvalidFrame && issue.Message.Contains("doesn't know what", StringComparison.Ordinal)).ToList();

        Assert.Equal(warnings, said.Count);
        Assert.All(said, issue => Assert.Equal(
            (IssueSeverity.Warning, "widgets[3].properties.agent", "Open the agent \"Clerk\" and say what it is for, and what to ask it."),
            (issue.Severity, issue.Path, issue.Recommendation)));
    }

    [Fact]
    public async Task Usage_AssistantAndToolOfAnAgentAWorkflowNames_ListTheProject()
    {
        var assistants = await _client.GetFromJsonAsync<JsonElement>("api/v1/assistants?search=Local&page=1&pageSize=12", Ct);
        var local = assistants.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "Local").GetProperty("id").GetGuid();
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst, new AgentDefinition { Name = "Unused", Assistant = "Local Ollama" });
        await SaveAsync(Asking("analyst"));
        await NeuRailAppFactory.CreateProjectAsync(_client, "Doesn't");

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/assistants/{local}/usage", Ct);

        Assert.Equal("Agents", Assert.Single(usage!.Projects));
    }

    [Fact]
    public async Task Workflows_New_GetsItsOwnIdOpensEmptyAndIsListedAfterMain()
    {
        var created = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto("  Checks  "), Ct);
        var second = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto("Reports"), Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(new ProjectWorkflowDto("flow-2", "Checks"), await created.Content.ReadFromJsonAsync<ProjectWorkflowDto>(Ct));
        Assert.Equal($"/api/v1/projects/{_projectId}/workflows/flow-2", created.Headers.Location?.OriginalString);
        Assert.Equal(new ProjectWorkflowDto("flow-3", "Reports"), await second.Content.ReadFromJsonAsync<ProjectWorkflowDto>(Ct));
        Assert.Equal(
            [new ProjectWorkflowDto("main", "Main"), new ProjectWorkflowDto("flow-2", "Checks"), new ProjectWorkflowDto("flow-3", "Reports")],
            (await ProjectAsync()).Workflows);
        var opened = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{_projectId}/workflows/flow-2", JsonSerializerOptions.Web, Ct))!;
        Assert.Equal((1, "flow-2", "Checks", 0), (opened.Version, opened.Document.Id, opened.Document.Name, opened.Document.Widgets.Count));
    }

    [Fact]
    public async Task Workflows_TwoOfAProject_RunWithTheSameAgent()
    {
        await NeuRailAppFactory.SetAgentsAsync(_client, _projectId, Analyst with { AskBeforeEveryCall = false });
        (await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto("Second"), Ct)).EnsureSuccessStatusCode();
        var second = Asking("Analyst") with { Id = "flow-2", Name = "Second" };
        (await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/workflows/flow-2", new WorkflowSaveDto(1, second), Ct)).EnsureSuccessStatusCode();

        var main = await RunAsync(Asking("Analyst"));
        var other = await ReadAsync(await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/flow-2/runs", new RunRequestDto(second), Ct));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(main[^1]).Status);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(other[^1]).Status);
        Assert.Equal("flow-2", Assert.IsType<RunStarted>(other[0]).WorkflowId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Two\nlines")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task Workflows_NewWithABadName_Is400AtTheNameAndAddsNothing(string name)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto(name), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("1 to 100 characters on one line", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").GetProperty("name")[0].GetString(), StringComparison.Ordinal);
        Assert.Single((await ProjectAsync()).Workflows);
    }

    [Fact]
    public async Task Workflows_NewInAnotherWorkspacesProject_Is404AndAddsNothing()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto("Mine now"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/projects/{_projectId}/workflows/flow-2", Ct)).StatusCode);
        Assert.Single((await ProjectAsync()).Workflows);
    }

    [Fact]
    public async Task Workflows_NewPastTheMostAProjectHolds_Is400()
    {
        var workspace = Guid.Empty;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            workspace = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters().Where(project => project.Id == _projectId).Select(project => project.WorkspaceId).SingleAsync(Ct);
        }

        await _factory.ChangeInWorkspaceAsync(workspace, db =>
        {
            foreach (var number in Enumerable.Range(2, ProjectReadOptions.DefaultMaxWorkflows - 1))
            {
                db.Workflows.Add(WorkflowRows.New(_projectId, $"flow-{number}", WorkflowSerializer.Write(new WorkflowDocument { Id = $"flow-{number}", Name = $"W{number}" }), DateTime.UtcNow, null));
            }

            return Task.CompletedTask;
        });

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows", new WorkflowCreateDto("One more"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("at most 100 workflows", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Workflows_New_WithoutAntiforgeryToken_Is400AndAddsNothing()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/projects/{_projectId}/workflows") { Content = JsonContent.Create(new WorkflowCreateDto("Forged")) };
        var token = _client.DefaultRequestHeaders.GetValues(NeuRailAppFactory.AntiforgeryHeader).Single();
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.SendAsync(request, Ct);

        _client.DefaultRequestHeaders.Add(NeuRailAppFactory.AntiforgeryHeader, token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single((await ProjectAsync()).Workflows);
    }

    private static WidgetNode Start(string text) =>
        Node("in", "flowchemy.start", new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Text", ["value"] = text }) }, version: 2);

    // Variables into a Hub whose Agent card names an agent (DEC-173; an LLM Chat that named it until M37).
    private static WorkflowDocument Asking(string agent) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [Start("Hi"), Node("card", "flowchemy.agent", new JsonObject { ["agent"] = agent }, version: 2), Node("llm", "flowchemy.hub")],
        Links = [new Link("in.text", "llm.brief"), new Link("card.out", "llm.agent")],
    };

    private string Path(string what) => $"api/v1/projects/{_projectId}/workflows/main/{what}";

    private Task<HttpResponseMessage> ConfigureAsync(ProjectConfiguration configuration) =>
        _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/configuration", configuration, Ct);

    private async Task<ProjectDto> ProjectAsync() => (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{_projectId}", JsonSerializerOptions.Web, Ct))!;

    private async Task<WorkflowDto> WorkflowAsync() =>
        (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{_projectId}/workflows/main", JsonSerializerOptions.Web, Ct))!;

    private async Task SaveAsync(WorkflowDocument workflow)
    {
        var version = (await WorkflowAsync()).Version;
        (await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main", new WorkflowSaveDto(version, workflow), Ct)).EnsureSuccessStatusCode();
    }

    private async Task<string> StoredAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Workflows.IgnoreQueryFilters().Where(row => row.ProjectId == _projectId).Select(row => row.Document).SingleAsync(Ct);
    }

    private async Task<CheckResultDto> CheckAsync(WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync(Path("check"), new CheckRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<List<RunEvent>> RunAsync(WorkflowDocument workflow) => await ReadAsync(await _client.PostAsJsonAsync(Path("runs"), new RunRequestDto(workflow), Ct));

    private static async Task<List<RunEvent>> ReadAsync(HttpResponseMessage response)
    {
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
