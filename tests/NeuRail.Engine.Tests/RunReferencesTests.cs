using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// The engine fills <c>$var:</c>, <c>$api:</c> and expressions before a widget runs (R1.45, R1.51): keys only reach the
/// properties that send to a server, never come back out, and a step that used one is never cached.
/// </summary>
public sealed class RunReferencesTests
{
    private const string KeyValue = "sk-live-0123456789";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_StaticVariables_FillsThemInTextAndPairs()
    {
        var references = new FakeReferences { Variables = { ["Audience"] = "new hires", ["Tone"] = "friendly" } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject
        {
            ["note"] = "For $var:audience",
            ["headers"] = new JsonObject { ["X-Tone"] = "$var:Tone" },
        })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        Assert.Contains("c succeeded: text=https://api.example.com/v1|||For new hires|X-Tone=friendly", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_MissingVariable_FailsWithFch5004()
    {
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["note"] = "For $var:Nobody" })]);

        var events = await Harness(new FakeReferences()).RunAsync(workflow, Token);

        var issue = Assert.Single(events.OfType<IssueRaised>());
        Assert.Equal(IssueCodes.VariableNotFound, issue.Issue.Code);
        Assert.Contains("Nobody", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
        Assert.Equal(RunStatus.Failed, events.OfType<RunCompleted>().Single().Status);
    }

    [Fact]
    public async Task RunAsync_RuntimeVariable_IsSetByOneStepAndReadByTheNext()
    {
        var workflow = Workflow(
            [
                Node("r", "test.remember", new JsonObject { ["name"] = "Count", ["value"] = "2 * 21" }),
                Node("c", "test.call", new JsonObject { ["note"] = "count=$var:Count" }),
            ],
            ("r.text", "c.in"));

        var events = await Harness(new FakeReferences()).RunAsync(workflow, Token);

        Assert.Equal(
            ["run of main started", "r started", "r succeeded: text=42", "c started", "c succeeded: text=https://api.example.com/v1|||count=42|", "c published text \"\": https://api.example.com/v1|||count=42|", "run Succeeded"],
            events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_RuntimeValueWithAReference_IsRefused()
    {
        var workflow = Workflow([Node("r", "test.remember", new JsonObject { ["name"] = "Sneaky", ["value"] = "'$api:Key'" })]);

        var events = await Harness(new FakeReferences()).RunAsync(workflow, Token);

        Assert.Equal(RunStatus.Failed, events.OfType<RunCompleted>().Single().Status);
        Assert.Contains("$", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ApiKeyInASendingProperty_SendsItToTheTargetHostAndRedactsIt()
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject
        {
            ["url"] = "https://API.Example.com/v1/chat",
            ["token"] = "Bearer $api:OpenAI",
        })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        var use = Assert.Single(references.Uses);
        Assert.Equal(("test.call", "token", "OpenAI", "api.example.com"), (use.WidgetType, use.Property, use.Name, use.TargetHost));
        var described = string.Join("\n", events.Select(EngineHarness.Describe));
        Assert.DoesNotContain(KeyValue, described, StringComparison.Ordinal);
        Assert.Contains("|Bearer [redacted]|", described, StringComparison.Ordinal);
        Assert.Equal(RunStatus.Succeeded, events.OfType<RunCompleted>().Single().Status);
    }

    [Theory]
    [InlineData("Bearer $api:Svc$var:Suffix", "Admin")]
    [InlineData("Bearer $api:Svc $api$var:Suffix", ":SvcAdmin")]
    public async Task RunAsync_VariableNextToAnApiKey_CantChangeWhichKeyIsSent(string token, string suffix)
    {
        // Security review (M11.1): a value filled next to $api: must not pick another key; For Each's {{item}} is filled
        // the same way, after variables.
        var references = new FakeReferences { Variables = { ["Suffix"] = suffix }, Keys = { ["Svc"] = KeyValue, ["SvcAdmin"] = "sk-admin-999" } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["url"] = "https://api.example.com/v1", ["token"] = token })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        Assert.Empty(references.Uses);
        Assert.Contains(events, runEvent => runEvent is IssueRaised { Issue.Code: IssueCodes.InvalidPropertyValue });
        Assert.Equal(RunStatus.Failed, events.OfType<RunCompleted>().Single().Status);
    }

    [Theory]
    [InlineData("http://api.example.com/v1/chat")]
    [InlineData("http://203.0.113.7/v1")]
    public async Task RunAsync_ApiKeyOverPlainHttpToAPublicHost_FailsWithoutAskingForTheKey(string url)
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["url"] = url, ["token"] = "Bearer $api:OpenAI" })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        Assert.Empty(references.Uses);
        Assert.Equal(IssueCodes.ApiKeyRefused, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
        Assert.Contains("plain http", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
        Assert.Equal(RunStatus.Failed, events.OfType<RunCompleted>().Single().Status);
    }

    [Theory]
    [InlineData("http://localhost:11434/api")]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("http://[::1]:8080")]
    [InlineData("http://192.168.1.20/v1")]
    [InlineData("http://10.0.0.5/v1")]
    [InlineData("http://172.20.0.2/v1")]
    public async Task RunAsync_ApiKeyOverPlainHttpToALocalHost_FillsIt(string url)
    {
        var references = new FakeReferences { Keys = { ["Local"] = KeyValue } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["url"] = url, ["token"] = "Bearer $api:Local" })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        Assert.Single(references.Uses);
        Assert.Equal(RunStatus.Succeeded, events.OfType<RunCompleted>().Single().Status);
    }

    [Fact]
    public async Task RunAsync_WidgetFailsWithItsKey_RedactsTheMessageAndTheOutputItLeft()
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var workflow = Workflow(
            [
                Node("l", "test.leaky", new JsonObject { ["token"] = "$api:OpenAI" }),
                Node("j", "test.join").WithInput("parts", ifSourceFails: SourceFailure.Continue),
                Node("s", "test.sink"),
            ],
            ("l.text", "j.parts"), ("j.text", "s.text"));

        var events = await Harness(references).RunAsync(workflow, Token);

        var described = string.Join("\n", events.Select(EngineHarness.Describe));
        Assert.DoesNotContain(KeyValue, described, StringComparison.Ordinal);
        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal("The server refused [redacted].", failed.Message);
        Assert.Equal("Check [redacted].", failed.Recommendation);
        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.DoesNotContain(
            KeyValue, string.Join("|", step.Inputs.Select(port => port.Text).Concat(step.Outputs.Select(port => port.Text))), StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_FailedStepsTrace_ReportedWithTheKeyRedacted()
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var workflow = Workflow([Node("l", "test.leaky", new JsonObject { ["token"] = "$api:OpenAI" })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        var trace = Assert.Single(events.OfType<TraceRaised>());
        Assert.Equal("l", trace.WidgetId);
        Assert.Equal(TraceKind.Query, trace.Entry.Kind);
        Assert.Equal("Calling with [redacted].", trace.Entry.Message);
        Assert.Equal("[redacted]", trace.Entry.Details!["token"]);
        Assert.True(events.IndexOf(trace) < events.FindIndex(each => each is WidgetFailed));
    }

    [Fact]
    public async Task RunAsync_WidgetLogsItsKey_TheLogHasItRedactedWithTheRunAndWidgetIds()
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var workflow = Workflow([Node("l", "test.leaky", new JsonObject { ["token"] = "$api:OpenAI" })]);
        var harness = Harness(references);

        var events = await harness.RunAsync(workflow, Token);

        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Message.Contains(KeyValue, StringComparison.Ordinal) || entry.Exception?.ToString().Contains(KeyValue, StringComparison.Ordinal) == true);
        var plain = Assert.Single(harness.Logger.Entries, entry => entry.EventId.Id == 9001);
        Assert.Equal("Calling with [redacted].", plain.Message);
        var runId = Assert.IsType<RunStarted>(events[0]).RunId;
        Assert.Equal([new("RunId", runId), new("WidgetId", "l"), new("Message", plain.Message)], plain.State);
        // The exception's text held the key, so it is logged as redacted text and the object is not passed on.
        var failed = Assert.Single(harness.Logger.Entries, entry => entry.EventId.Id == 9002);
        Assert.Null(failed.Exception);
        Assert.StartsWith("Call to https://api.example.com/v1 failed.", failed.Message, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: Refused [redacted]", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_WidgetAsksForAnUnlistedService_GetsNothingAndIsLoggedOncePerTypeAndRun()
    {
        // Uri is in the container but isn't a widget service here; two widgets ask for it in one run.
        var services = new ServiceCollection().AddSingleton(new Uri("http://localhost:11434")).BuildServiceProvider();
        var harness = new EngineHarness(services: services);

        var events = await harness.RunAsync(Workflow([Node("a", "test.who"), Node("b", "test.who")]), new RunOptions { UseCache = false }, Token);

        Assert.Equal(["workspace-1/a", "workspace-1/b"], events.OfType<ResultPublished>().Select(result => $"{result.Value}"));
        var refused = Assert.Single(harness.Logger.Entries, entry => entry.EventId.Id == 2007);
        Assert.Equal(LogLevel.Warning, refused.Level);
        Assert.Contains("a widget asked for System.Uri, which isn't a widget service", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ManyTraceEntries_CappedPerRunWithOneWarning()
    {
        var references = new FakeReferences { Keys = { ["Any"] = KeyValue } };
        var workflow = Workflow(
            [
                Node("a", "test.tracing", new JsonObject { ["count"] = 1_500, ["token"] = "$api:Any" }),
                Node("b", "test.tracing", new JsonObject { ["count"] = 1_500 }),
            ]);

        var events = await Harness(references).RunAsync(workflow, Token);

        var traces = events.OfType<TraceRaised>().ToList();
        Assert.Equal(TraceEntry.MaxPerRun + 1, traces.Count);
        Assert.Equal(1_500, traces.Count(trace => trace.WidgetId == "a"));
        Assert.Equal("Step 0 with [redacted].", traces[0].Entry.Message);
        Assert.Equal(TraceKind.Warning, traces[^1].Entry.Kind);
        Assert.Contains("stopped at 2,000 entries", traces[^1].Entry.Message, StringComparison.Ordinal);
        Assert.IsType<RunCompleted>(events[^1]);
        Assert.Equal(RunStatus.Succeeded, ((RunCompleted)events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_ApiKeyWithoutATargetHost_AsksWithNoHost()
    {
        var references = new FakeReferences { Keys = { ["Any"] = KeyValue } };
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["anywhere"] = "$api:Any" })]);

        await Harness(references).RunAsync(workflow, Token);

        Assert.Null(Assert.Single(references.Uses).TargetHost);
    }

    [Theory]
    [InlineData("note")]
    [InlineData("headers")]
    public async Task RunAsync_ApiKeyOutsideASendingProperty_FailsWithFch3008(string property)
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        JsonNode value = property == "headers" ? new JsonObject { ["Authorization"] = "$api:OpenAI" } : "$api:OpenAI";
        var workflow = Workflow([Node("c", "test.call", new JsonObject { [property] = value })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        // Caught when the workflow is analysed, before any widget starts.
        Assert.Contains(events.OfType<RunCompleted>().Single().Issues, issue => issue.Code == IssueCodes.ApiKeyNotAllowedHere);
        Assert.Empty(events.OfType<WidgetStarted>());
        Assert.Empty(references.Uses);
        Assert.Equal(RunStatus.Failed, events.OfType<RunCompleted>().Single().Status);
    }

    [Fact]
    public async Task RunAsync_ApiKeyRefused_FailsWithFch5006AndTheReason()
    {
        var references = new FakeReferences { Refusal = ApiKeyGrant.Refused("the key OpenAI may only go to api.openai.com.", "Use another key.") };
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["token"] = "$api:OpenAI" })]);

        var events = await Harness(references).RunAsync(workflow, Token);

        Assert.Equal(IssueCodes.ApiKeyRefused, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
        Assert.Contains("may only go to api.openai.com", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ApiKeyMissing_FailsWithFch5005()
    {
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["token"] = "$api:Nobody" })]);

        var events = await Harness(new FakeReferences()).RunAsync(workflow, Token);

        Assert.Equal(IssueCodes.ApiKeyNotFound, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
    }

    [Fact]
    public async Task RunAsync_StepThatUsedAKey_IsNeverCached()
    {
        var references = new FakeReferences { Keys = { ["OpenAI"] = KeyValue } };
        var harness = Harness(references);
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["token"] = "$api:OpenAI" })]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);

        Assert.False(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
        Assert.Equal(2, references.Uses.Count);
    }

    [Fact]
    public async Task RunAsync_StepWithAVariableOnly_IsCachedForTheSameValue()
    {
        var references = new FakeReferences { Variables = { ["Audience"] = "new hires" } };
        var harness = Harness(references);
        var workflow = Workflow([Node("c", "test.call", new JsonObject { ["note"] = "$var:Audience" })]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);
        references.Variables["Audience"] = "managers";
        var third = await harness.RunAsync(workflow, options, Token);

        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
        Assert.False(Assert.Single(third.OfType<WidgetSucceeded>()).FromCache);
    }

    [Theory]
    [InlineData("assistant", "Local")]
    [InlineData("credential", "Ollama")]
    [InlineData("ontology", "$onto:Sales")]
    public async Task RunAsync_NamedSettingsEdited_StepIsNotReusedFromTheCache(string property, string name)
    {
        var references = new FakeReferences { Stamps = { [$"{property}:{name}"] = "1" } };
        var harness = Harness(references);
        var workflow = Workflow([Node("a", "test.assisted", new JsonObject { [property] = name })]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);
        references.Stamps[$"{property}:{name}"] = "2";
        var third = await harness.RunAsync(workflow, options, Token);

        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
        Assert.False(Assert.Single(third.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_InvalidExpression_FailsBeforeTheRunWithFch3007()
    {
        var workflow = Workflow([Node("r", "test.remember", new JsonObject { ["value"] = "1 +" })]);

        var events = await Harness(new FakeReferences()).RunAsync(workflow, Token);

        Assert.Contains(events.OfType<RunCompleted>().Single().Issues, issue => issue.Code == IssueCodes.InvalidExpression);
        Assert.Empty(events.OfType<WidgetStarted>());
    }

    [Fact]
    public async Task RunAsync_ProjectTimeoutBelowTheServers_UsesItAndPointsToTheConfiguration()
    {
        var harness = Harness(new FakeReferences(), new EngineOptions { WidgetTimeoutSeconds = 120 });
        await using var events = harness.Runner.RunAsync(
            Workflow([Node("w", "test.waiting")]), EngineHarness.WorkspaceId, new RunOptions { WidgetTimeoutSeconds = 5 }, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        harness.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.True(await next);
        var failed = Assert.IsType<WidgetFailed>(events.Current);
        Assert.Equal("Waiting didn't finish within 5 seconds.", failed.Message);
        Assert.Contains("project's Configuration", failed.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_ProjectTimeoutAboveTheServers_KeepsTheServers()
    {
        var harness = Harness(new FakeReferences(), new EngineOptions { WidgetTimeoutSeconds = 10 });
        await using var events = harness.Runner.RunAsync(
            Workflow([Node("w", "test.waiting")]), EngineHarness.WorkspaceId, new RunOptions { WidgetTimeoutSeconds = 3600 }, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        harness.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.True(await next);
        Assert.Equal("Waiting didn't finish within 10 seconds.", Assert.IsType<WidgetFailed>(events.Current).Message);
    }

    // R7.12: a click on the failure opens the field, as it does for Check's issues (DEC-149).
    [Theory]
    [InlineData("test.call", "note", "\"For $var:Nobody\"", IssueCodes.VariableNotFound)]
    [InlineData("test.call", "headers", """{"X-Tone":"$var:Nobody"}""", IssueCodes.VariableNotFound)]
    [InlineData("test.call", "token", "\"$api:Nobody\"", IssueCodes.ApiKeyNotFound)]
    [InlineData("test.remember", "value", "\"1 / 0\"", IssueCodes.InvalidExpression)]
    [InlineData("test.source", "value", "\"$var:Empty\"", IssueCodes.RequiredPropertyMissing)]
    public async Task RunAsync_FailureAboutOneProperty_NamesIt(string type, string property, string value, string code)
    {
        var workflow = Workflow([Node("w", type, new JsonObject { [property] = JsonNode.Parse(value) })]);

        var events = await Harness(new FakeReferences { Variables = { ["Empty"] = "" } }).RunAsync(workflow, Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal((code, property), (failed.Code, failed.Property));
        Assert.All(events.OfType<IssueRaised>(), raised => Assert.Equal(new IssueTarget { WidgetId = "w", Property = property }, raised.Issue.Target));
    }

    private static EngineHarness Harness(FakeReferences references, EngineOptions? options = null)
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(time).AddWidgetService<TimeProvider>()
            .AddSingleton<IWorkspaceReferences>(references)
            .BuildServiceProvider();
        return new EngineHarness(options, services: services, time: time);
    }

    private sealed class FakeReferences : IWorkspaceReferences
    {
        public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ApiKeyGrant? Refusal { get; init; }

        public List<ApiKeyUse> Uses { get; } = [];

        public Dictionary<string, string> Stamps { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>(Variables, StringComparer.OrdinalIgnoreCase));

        public Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken)
        {
            Uses.Add(use);
            return Task.FromResult(Refusal ?? (Keys.TryGetValue(use.Name, out var value) ? ApiKeyGrant.Granted(value) : ApiKeyGrant.Missing(use.Name)));
        }

        public Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken) =>
            Task.FromResult(Stamps.GetValueOrDefault($"{editor}:{name}"));
    }
}
