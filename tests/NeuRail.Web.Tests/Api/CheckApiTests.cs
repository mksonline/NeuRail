using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Sensitivity = NeuRail.Core.Data.Sensitivity;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>Check (R1.24, R1.58, demo step 24): every issue a run would stop on, without running, and a cost estimate.</summary>
public sealed class CheckApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024, AllowPrivateNetworks = true };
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
    public async Task Check_CredentialThatIsNotThere_IsAnErrorAtItsWidget()
    {
        var result = await CheckAsync(HelloWorld);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.CredentialNotFound);
        Assert.Equal(("llm", IssueSeverity.Error), (issue.Target?.WidgetId, issue.Severity));
    }

    [Fact]
    public async Task Check_KeyTypedIntoAProperty_WarnsAtItsWidgetWithoutTheValue()
    {
        const string key = "sk-abcdefghijklmnop1234";
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("in", "flowchemy.text-input", new JsonObject { ["value"] = key })] };

        var response = await _client.PostAsJsonAsync(CheckPath(), new CheckRequestDto(workflow), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var result = JsonSerializer.Deserialize<CheckResultDto>(body, JsonSerializerOptions.Web)!;

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.SecretInProperty);
        Assert.Equal(("in", IssueSeverity.Warning), (issue.Target?.WidgetId, issue.Severity));
        Assert.Equal("widgets[0].properties.rows", issue.Path);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_WidgetWithPlaceholders_ReturnsItsTextAsTheNextWidgetGetsIt()
    {
        var brief = Node("ask", "flowchemy.brief", new JsonObject { ["brief"] = "Explain {input} to {who}.", ["tone"] = "$var:Tone" }) with { Version = 2 };

        var result = await CheckAsync(HelloWorld with { Widgets = [brief], Links = [] });

        Assert.Equal(new Dictionary<string, string> { ["ask"] = "Explain {input} to {who}.\n\nTone: $var:Tone" }, result.Previews);
        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.PlaceholderWithoutValue && issue.Path == "widgets[0].properties.brief");
    }

    [Fact]
    public async Task Check_MoreProblemsThanTheLimit_ListsTheFirstAndSumsUpTheRest()
    {
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [.. Enumerable.Range(0, 150).Select(i => Node($"out{i}", "flowchemy.save-to-store")), .. Enumerable.Range(0, 60).Select(i => Node($"x{i}", "flowchemy.nope"))],
        };

        var result = await CheckAsync(workflow);

        Assert.Equal(ProjectReadOptions.DefaultMaxIssues + 1, result.Issues.Count);
        Assert.Equal((IssueCodes.TooLargeOrTooDeep, IssueSeverity.Error), (result.Issues[^1].Code, result.Issues[^1].Severity));
    }

    [Fact]
    public async Task Check_ReadyWorkflowBeforeAnyRun_CountsModelCallsWithoutInputTokens()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);

        var result = await CheckAsync(HelloWorld);

        Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal((1, 0, (int?)null, (DateTime?)null), (result.Estimate.ModelCalls, result.Estimate.ExternalCalls, result.Estimate.InputTokens, result.Estimate.FromRunAt));
        Assert.Empty(result.Upgrades);
    }

    [Theory]
    [InlineData("claude", 0.2, 1)]
    [InlineData("claude", 0.7, 0)]
    [InlineData("echo", 0.2, 0)]
    public async Task Check_TemperatureSetForClaude_SaysOnceThatItIsntSent(string kind, double temperature, int notices)
    {
        await _client.PostAsJsonAsync("api/v1/credentials", kind == "claude" ? Claude("Local Ollama") : CredentialApiTests.Echo("Local Ollama"), Ct);

        var result = await CheckAsync(WithModel(new JsonObject { ["temperature"] = temperature }));

        var found = result.Issues.Where(issue => issue.Message.Contains("temperature", StringComparison.Ordinal)).ToList();
        Assert.Equal(notices, found.Count);
        Assert.All(found, issue =>
        {
            Assert.Equal(("llm", IssueSeverity.Info), (issue.Target?.WidgetId, issue.Severity));
            Assert.EndsWith(".properties.temperature", issue.Path, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Check_AssistantWithATemperatureOnClaude_SaysItIsntSent()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", Claude("Hosted"), Ct);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/assistants", Assistant("Writer", "Hosted", 0.3), Ct)).StatusCode);

        var result = await CheckAsync(WithModel(new JsonObject { ["assistant"] = "Writer", ["credential"] = null, ["model"] = null }));

        var issue = Assert.Single(result.Issues, issue => issue.Message.Contains("temperature", StringComparison.Ordinal));
        Assert.Contains("\"Writer\"", issue.Message, StringComparison.Ordinal);
        Assert.EndsWith(".properties.assistant", issue.Path, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://api.anthropic.com", true)]
    [InlineData("http://127.0.0.1:8099", false)]
    public async Task Check_ConfidentialStoreIntoClaude_IsRefusedUnlessItsAddressIsLocal(string baseUrl, bool refused)
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", Claude("Local Ollama", baseUrl), Ct)).StatusCode);
        var workflow = WithModel([]);
        workflow = workflow with
        {
            Widgets = [Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" }), .. workflow.Widgets.Where(widget => widget.Id == "llm")],
            Links = [new Link("loader.documents", "llm.prompt")],
        };

        var result = await CheckAsync(workflow);

        Assert.Equal(refused, result.Issues.Any(issue => issue.Code == IssueCodes.ConfidentialToExternal && issue.Target?.WidgetId == "llm"));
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
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        await CreateStoreAsync("Shared", Sensitivity.Internal);
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" }),
                Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Shared", ["path"] = "copy.md" }),
            ],
            Links = [new Link("loader.documents", "save.text")],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Equal(("save", IssueSeverity.Error), (issue.Target?.WidgetId, issue.Severity));
    }

    [Fact]
    public async Task Check_SqliteDatabaseOnAConfidentialStoreSentToAHostedModel_ShowsFch5009()
    {
        await CreateStoreAsync("Ledgers", Sensitivity.Confidential);
        var database = new CredentialInputDto(
            "Invoices",
            "database",
            new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Ledgers", ["path"] = "invoices.db" },
            new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-0000"), Ct)).StatusCode);
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("invoices", "flowchemy.data-table", new JsonObject { ["connection"] = "Invoices", ["tableName"] = "Invoices" }),
                Node("chat", "flowchemy.llm-chat", new JsonObject { ["credential"] = "Hosted" }),
            ],
            Links = [new Link("invoices.table", "chat.prompt")],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Equal(("chat", IssueSeverity.Error), (issue.Target?.WidgetId, issue.Severity));
    }

    [Fact]
    public async Task Check_SqliteDatabaseOnAStoreTheConfigurationDoesntAllow_ShowsFch5007AtTheConnection()
    {
        await CreateStoreAsync("Ledgers", Sensitivity.Internal);
        var database = new CredentialInputDto(
            "Invoices",
            "database",
            new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Ledgers", ["path"] = "invoices.db" },
            new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
        var configured = await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/configuration", new ProjectConfiguration { Credentials = ["Invoices"], Stores = ["Other"] }, Ct);
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        var workflow = HelloWorld with
        {
            Widgets = [Node("invoices", "flowchemy.data-table", new JsonObject { ["connection"] = "Invoices", ["tableName"] = "Invoices" })],
            Links = [],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.NotAllowedInProject);
        Assert.Equal(("invoices", "widgets[0].properties.connection"), (issue.Target?.WidgetId, issue.Path));
        Assert.Contains("Ledgers", issue.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$store:Secret", "people.csv", true, true)]
    [InlineData("Ledger", "People", true, true)]
    [InlineData("$store:Secret", "people.csv", false, false)]
    [InlineData("$store:Open", "people.csv", true, false)]
    public async Task Check_JoinedTableOfAConfidentialStoreSentToAHostedModel_ShowsFch5009(string source, string table, bool isJoined, bool isRefused)
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        await CreateStoreAsync("Open", Sensitivity.Internal);
        await MapAsync(source, table);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-0000"), Ct)).StatusCode);

        // Nothing is linked into the map, so what it reads is named only in the ontology.
        var result = await CheckAsync(HelloWorld with
        {
            Widgets = [Node("map", "flowchemy.data-map", new JsonObject { ["ontologyName"] = "$onto:Hr" }), Node("chat", "flowchemy.llm-chat", new JsonObject { ["credential"] = "Hosted" })],
            Links = isJoined ? [new Link("map.joined", "chat.prompt")] : [],
        });

        Assert.Equal(isRefused ? ["chat"] : [], result.Issues.Where(issue => issue.Code == IssueCodes.ConfidentialToExternal).Select(issue => issue.Target?.WidgetId));
    }

    [Fact]
    public async Task Check_JoinedTableOfSourcesTheConfigurationDoesntAllow_ShowsFch5007()
    {
        await CreateStoreAsync("Secret", Sensitivity.Internal);
        await MapAsync("Ledger", "People");
        var configured = await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/configuration", new ProjectConfiguration { Credentials = ["Other"], Stores = ["Other"] }, Ct);
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        var map = Node("map", "flowchemy.data-map", new JsonObject { ["ontologyName"] = "$onto:Hr" });

        var joined = await CheckAsync(HelloWorld with { Widgets = [map, Node("shown", "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2 }], Links = [new Link("map.joined", "shown.input")] });
        var unread = await CheckAsync(HelloWorld with { Widgets = [map], Links = [] });

        var issues = joined.Issues.Where(issue => issue.Code == IssueCodes.NotAllowedInProject).ToList();
        Assert.Equal(2, issues.Count);
        Assert.All(issues, issue => Assert.Equal(("map", "widgets[0].properties.ontologyName"), (issue.Target?.WidgetId, issue.Path)));
        Assert.Contains(issues, issue => issue.Message.Contains("credential \"Ledger\"", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Message.Contains("document store \"Secret\"", StringComparison.Ordinal));
        Assert.DoesNotContain(unread.Issues, issue => issue.Code == IssueCodes.NotAllowedInProject);
    }

    // A map of one thing, and a SQLite database in the store Secret.
    private async Task MapAsync(string source, string table)
    {
        var database = new CredentialInputDto(
            "Ledger", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Secret", ["path"] = "people.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
        var ontology = $$"""
            classes:
              Person: { slots: [name, team], annotations: { neurail.source: "{{source}}", neurail.table: {{table}}, neurail.status: confirmed } }
            slots:
              name: { identifier: true }
              team: {}
            """.ReplaceLineEndings("\n");
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Hr", null, OntologyFormat.Yaml, ontology), Ct)).StatusCode);
    }

    [Fact]
    public async Task Check_DataTableQueryThatWrites_ShowsFch7401AtTheQuery()
    {
        await CreateSqliteDatabaseAsync();
        var workflow = HelloWorld with
        {
            Widgets = [Node("invoices", "flowchemy.data-table", new JsonObject { ["connection"] = "Invoices", ["query"] = "DELETE FROM Invoices" })],
            Links = [],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.QueryNotARead);
        Assert.Equal(("invoices", IssueSeverity.Error, "widgets[0].properties.query"), (issue.Target?.WidgetId, issue.Severity, issue.Path));
    }

    [Fact]
    public async Task Check_DataTableQueryWithSelectStar_ShowsTheWarning()
    {
        await CreateSqliteDatabaseAsync();
        var workflow = HelloWorld with
        {
            Widgets = [Node("invoices", "flowchemy.data-table", new JsonObject { ["connection"] = "Invoices", ["query"] = "SELECT * FROM Invoices WHERE client = {{item}}" })],
            Links = [],
        };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.QuerySelectStar);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
    }

    [Fact]
    public async Task Check_DataTableFillAsAName_ShowsFch7410()
    {
        await CreateSqliteDatabaseAsync();
        var workflow = HelloWorld with
        {
            Widgets = [Node("invoices", "flowchemy.data-table", new JsonObject { ["connection"] = "Invoices", ["query"] = "SELECT a FROM \"{{item}}\"" })],
            Links = [],
        };

        var result = await CheckAsync(workflow);

        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.QueryFillAsName && issue.Path == "widgets[0].properties.query");
    }

    private async Task CreateSqliteDatabaseAsync()
    {
        await CreateStoreAsync("Ledgers", Sensitivity.Internal);
        var database = new CredentialInputDto(
            "Invoices",
            "database",
            new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Ledgers", ["path"] = "invoices.db" },
            new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
    }

    [Fact]
    public async Task Check_AnotherWorkspacesProjectOrUnknownWorkflow_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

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
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync(CheckPath(), new CheckRequestDto(HelloWorld), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Check_ConfidentialListIntoForEach_TaintsEveryWidgetInItsFrame()
    {
        // The chat inside the frame isn't linked to the item, but it can read {{item}}: frame membership carries the taint (DEC-074).
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-0000"), Ct)).StatusCode);
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" }),
                Node("each", "flowchemy.for-each"),
                Node("ask", "flowchemy.text-input", new JsonObject { ["value"] = "Summarise {{item}}" }),
                Node("chat", "flowchemy.llm-chat", new JsonObject { ["credential"] = "Hosted" }),
            ],
            Links = [new Link("loader.documents", "each.documents"), new Link("ask.text", "chat.prompt"), new Link("chat.response", "each.result")],
            Frames = [new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 200), Widgets = ["ask", "chat"] }],
        };

        var result = await CheckAsync(workflow);

        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.ConfidentialToExternal && issue.Target?.WidgetId == "chat");
    }

    [Fact]
    public async Task Check_ConfidentialInsideAFrame_FollowsTheLoopBackToTheResults()
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.OpenAi("Hosted", "sk-test-0000"), Ct)).StatusCode);
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("list", "flowchemy.text-input", new JsonObject { ["value"] = "a" }),
                Node("each", "flowchemy.for-each"),
                Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" }),
                Node("chat", "flowchemy.llm-chat", new JsonObject { ["credential"] = "Hosted" }),
            ],
            Links = [new Link("list.text", "each.list"), new Link("loader.documents", "each.result"), new Link("each.results", "chat.prompt")],
            Frames = [new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 200), Widgets = ["loader"] }],
        };

        var result = await CheckAsync(workflow);

        Assert.Contains(result.Issues, issue => issue.Code == IssueCodes.ConfidentialToExternal && issue.Target?.WidgetId == "chat");
    }

    [Fact]
    public async Task Check_StartInput_CountsAsAKnownVariable()
    {
        var workflow = HelloWorld with
        {
            Widgets =
            [
                Node("start", "flowchemy.start", new JsonObject { ["inputs"] = new JsonObject { ["margin"] = "number" } }),
                Node("if", "flowchemy.if-else", new JsonObject { ["condition"] = "$var:margin < 0.10" }),
            ],
            Links = [],
        };

        var result = await CheckAsync(workflow);

        Assert.DoesNotContain(result.Issues, issue => issue.Code == IssueCodes.VariableNotFound);
    }

    [Fact]
    public async Task Check_RowsWhoseSharedVariableIsMissing_AreErrorsAtTheirRow()
    {
        var rows = new JsonArray(
            new JsonObject { ["name"] = "Region", ["from"] = "project" }, new JsonObject { ["name"] = "Currency", ["from"] = "workspace" },
            new JsonObject { ["name"] = "Year", ["from"] = "run", ["value"] = "$var:Unknown" });

        var result = await CheckAsync(HelloWorld with { Widgets = [Node("start", "flowchemy.start", new JsonObject { ["rows"] = rows }) with { Version = 2 }], Links = [] });

        Assert.Equal(
            [
                ("The project has no variable named Region.", "widgets[0].properties.rows.0"),
                ("The workspace has no variable named Currency with a value.", "widgets[0].properties.rows.1"),
                ("This workspace has no variable named \"Unknown\".", "widgets[0].properties.rows.2"),
            ],
            result.Issues.Where(issue => issue.Code == IssueCodes.VariableNotFound).Select(issue => (issue.Message, issue.Path)));
    }

    [Fact]
    public async Task Check_IssueOnAProperty_NamesTheWidgetAndTheProperty()
    {
        // R4.13: the browser shows a server issue under the field it is about.
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("in", "flowchemy.brief", new JsonObject { ["brief"] = string.Empty }) with { Version = 2 }] };

        var result = await CheckAsync(workflow);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.RequiredPropertyMissing);
        Assert.Equal(("in", "brief"), (issue.Target?.WidgetId, issue.Target?.Property));
    }

    [Fact]
    public async Task Check_WhatTheBrowserFindsItself_HasTheServersCodeWordingAndPlace()
    {
        // The editor's own checks (a required field, a number's range, an unlinked input) say what
        // the server says, word for word, so the two merge into one issue on the card instead of showing twice.
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                Node("in", "flowchemy.brief", new JsonObject { ["brief"] = string.Empty }) with { Version = 2 },
                Node("llm", "flowchemy.llm-chat", new JsonObject { ["temperature"] = 9 }),
                Node("start", "flowchemy.start", new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Year", ["type"] = "number", ["value"] = "soon" }) }) with { Version = 2 },
            ],
        };
        var catalog = await _client.GetFromJsonAsync<IReadOnlyList<NeuRail.Core.Descriptors.WidgetDescriptor>>("api/v1/widgets", JsonSerializerOptions.Web, Ct);
        var model = new NeuRail.Web.Client.Editor.EditorModel(catalog!);
        model.Load(workflow);

        var server = (await CheckAsync(workflow)).Issues;

        var browser = model.Nodes.SelectMany(node => model.IssuesOf(node).Select(issue => (Widget: node.Id, Issue: issue))).ToList();
        Assert.Equal(
            [IssueCodes.RequiredPropertyMissing, IssueCodes.RequiredInputNotLinked, IssueCodes.InvalidPropertyValue],
            browser.Select(found => found.Issue.Code).Where(code => code != IssueCodes.CredentialNotFound).Distinct());
        Assert.All(browser, found => Assert.Contains(
            server,
            issue => issue.Target?.WidgetId == found.Widget
                && (issue.Code, issue.Message, issue.Recommendation) == (found.Issue.Code, found.Issue.Message, found.Issue.Recommendation)
                && issue.Target == found.Issue.Target));
    }

    private static CredentialInputDto Claude(string name, string baseUrl = "https://api.anthropic.com") => new(
        name, "claude", new Dictionary<string, string?> { ["baseUrl"] = baseUrl }, new Dictionary<string, string?> { ["apiKey"] = "made-up-key" });

    private static AssistantInputDto Assistant(string name, string credential, double temperature) =>
        new(name, null, credential, "claude-opus-5-6", null, null, null, temperature, null);

    // Hello World with other settings on its LLM Chat; null takes one away.
    private static WorkflowDocument WithModel(JsonObject settings) => HelloWorld with
    {
        Widgets =
        [
            .. HelloWorld.Widgets.Select(widget =>
            {
                if (widget.Id != "llm")
                {
                    return widget;
                }

                var properties = (JsonObject)widget.Properties!.DeepClone();
                foreach (var (name, value) in settings)
                {
                    properties.Remove(name);
                    if (value is not null)
                    {
                        properties[name] = value.DeepClone();
                    }
                }

                return widget with { Properties = properties };
            }),
        ],
    };

    private string CheckPath() => $"api/v1/projects/{_projectId}/workflows/main/check";

    private async Task CreateStoreAsync(string name, Sensitivity sensitivity)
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
