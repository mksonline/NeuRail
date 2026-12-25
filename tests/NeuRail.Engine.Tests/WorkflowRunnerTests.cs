using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

public sealed class WorkflowRunnerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_Chain_StreamsEveryEventInOrder()
    {
        var harness = new EngineHarness();
        var workflow = Workflow(
            [Node("a", "test.source", new JsonObject { ["value"] = "Hello" }), Node("u", "test.upper"), Node("s", "test.sink")],
            ("a.text", "u.text"),
            ("u.upper", "s.text"));

        var events = await harness.RunAsync(workflow, Token);

        Assert.Equal(
            [
                "run of main started",
                "a started", "a succeeded: text=Hello",
                "u started", "u succeeded: upper=HELLO",
                "s started", "s succeeded", "s published text \"Result\": HELLO",
                "run Succeeded",
            ],
            events.Select(EngineHarness.Describe));
        Assert.Matches("^[0-9a-f]{32}$", Assert.IsType<RunStarted>(events[0]).RunId);
        Assert.Empty(Assert.IsType<RunCompleted>(events[^1]).Issues);
    }

    [Fact]
    public async Task RunAsync_Always_LogsTheRunButNoValues()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = "secret prompt" }), Node("s", "test.sink")], ("a.text", "s.text"));

        var events = await harness.RunAsync(workflow, Token);

        var runId = Assert.IsType<RunStarted>(events[0]).RunId;
        Assert.Contains(harness.Logger.Entries, entry => entry.EventId.Id == 2001 && entry.Message.Contains(runId, StringComparison.Ordinal));
        Assert.Contains(harness.Logger.Entries, entry => entry.EventId.Id == 2002 && entry.Message.Contains("Succeeded", StringComparison.Ordinal));
        Assert.DoesNotContain(harness.Logger.Entries, entry => entry.Message.Contains("secret prompt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WidgetsListedDownstreamFirst_RunsUpstreamFirst()
    {
        var workflow = Workflow([Node("s", "test.sink"), Node("u", "test.upper"), Node("a", "test.source")], ("a.text", "u.text"), ("u.upper", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(["a", "u", "s"], events.OfType<WidgetStarted>().Select(started => started.WidgetId));
    }

    [Fact]
    public async Task RunAsync_UnlinkedWidgets_RunInWorkflowOrder()
    {
        var workflow = Workflow([Node("b", "test.source"), Node("a", "test.source"), Node("c", "test.source")]);

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(["b", "a", "c"], events.OfType<WidgetStarted>().Select(started => started.WidgetId));
    }

    [Fact]
    public async Task RunAsync_DocumentsIntoTextInput_ConvertsThemToText()
    {
        var workflow = Workflow([Node("d", "test.documents"), Node("j", "test.join"), Node("s", "test.sink")], ("d.documents", "j.parts"), ("j.text", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(new OutputPreview("documents", "documents", "# A\n\nB"), Assert.Single(events.OfType<WidgetSucceeded>().First().Outputs));
        Assert.Equal("# A\n\nB", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_SeveralLinksIntoOneInput_GivesTheValuesInLinkOrder()
    {
        var workflow = Workflow(
            [Node("a", "test.source", new JsonObject { ["value"] = "A" }), Node("b", "test.source", new JsonObject { ["value"] = "B" }), Node("j", "test.join"), Node("s", "test.sink")],
            ("b.text", "j.parts"),
            ("a.text", "j.parts"),
            ("j.text", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal("B + A", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_WidgetWithTwoInputs_GetsEachInputItsOwnValues()
    {
        var workflow = Workflow(
            [Node("p", "test.source", new JsonObject { ["value"] = "> " }), Node("a", "test.source", new JsonObject { ["value"] = "A" }), Node("j", "test.join"), Node("s", "test.sink")],
            ("a.text", "j.parts"),
            ("p.text", "j.prefix"),
            ("j.text", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal("> A", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_LongOutput_ShortensOnlyThePreview()
    {
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = "Hello world" }), Node("s", "test.sink")], ("a.text", "s.text"));

        var events = await new EngineHarness(new EngineOptions { MaxPreviewLength = 5 }).RunAsync(workflow, Token);

        Assert.Equal("Hello…", Assert.Single(events.OfType<WidgetSucceeded>().First().Outputs).Text);
        Assert.Equal("Hello world", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_PreviewCutInsideACharacterPair_KeepsThePairWhole()
    {
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = "ab😀c" })]);

        var events = await new EngineHarness(new EngineOptions { MaxPreviewLength = 3 }).RunAsync(workflow, Token);

        Assert.Equal("ab…", Assert.Single(Assert.Single(events.OfType<WidgetSucceeded>()).Outputs).Text);
    }

    [Fact]
    public async Task RunAsync_OutputWithoutATextForm_HasAnEmptyPreview()
    {
        var catalog = new WidgetCatalog([typeof(DocumentsWidget)], new DataTypeRegistry([BuiltInDataTypes.Text, BuiltInDataTypes.Documents], []));

        var events = await new EngineHarness(catalog: catalog).RunAsync(Workflow([Node("d", "test.documents")]), Token);

        Assert.Equal(new OutputPreview("documents", "documents", string.Empty), Assert.Single(Assert.Single(events.OfType<WidgetSucceeded>()).Outputs));
    }

    [Fact]
    public async Task RunAsync_PublishedDocuments_CarryTheirDataType()
    {
        var workflow = Workflow([Node("d", "test.documents"), Node("k", "test.documents-sink")], ("d.documents", "k.documents"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        var published = Assert.Single(events.OfType<ResultPublished>());
        Assert.Equal("documents", published.DataType);
        Assert.Null(published.Title);
        Assert.Equal(2, Assert.IsAssignableFrom<IReadOnlyList<Document>>(published.Value).Count);
    }

    [Fact]
    public async Task RunAsync_PublishedValueWithoutADataType_FailsUnexpectedly()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("n", "test.number")]), Token);

        Assert.StartsWith("Number failed unexpectedly (reference: ", Assert.IsType<WidgetFailed>(events[2]).Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.WidgetFailure, Assert.IsType<WidgetFailed>(events[2]).Code);
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[3]).Status);
    }

    [Fact]
    public async Task RunAsync_ExpectedFailure_StopsTheRunWithTheRecommendation()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("r", "test.refusing"), Node("a", "test.source")]), Token);

        Assert.Equal(["run of main started", "r started", "r failed: Nope.", "run Failed"], events.Select(EngineHarness.Describe));
        Assert.Equal("Try something else.", Assert.IsType<WidgetFailed>(events[2]).Recommendation);

        // R4.15: a failure without a code of its own is a plain widget failure.
        Assert.Equal(IssueCodes.WidgetFailure, Assert.IsType<WidgetFailed>(events[2]).Code);
    }

    [Fact]
    public async Task RunAsync_FailureWithACode_CarriesItOnTheEvent()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("c", "test.coded")]), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal("ACME042", failed.Code);
        Assert.Equal("The ledger is closed.", failed.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("row 7: Ada <ada@example.com>")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456")]
    [InlineData("sk-abcdefghijklmnop1234")]
    public async Task RunAsync_FailureCodeThatIsNotACode_ReadsAsAPlainWidgetFailure(string code)
    {
        // DEC-118: a code built from data, too long or holding a secret never reaches the run's events.
        var events = await new EngineHarness().RunAsync(Workflow([Node("c", "test.coded", new JsonObject { ["code"] = code })]), Token);

        Assert.Equal(IssueCodes.WidgetFailure, Assert.Single(events.OfType<WidgetFailed>()).Code);
        Assert.Equal(IssueCodes.WidgetFailure, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
    }

    [Theory]
    [InlineData("reason", "reason")]
    [InlineData("nobody", null)]
    [InlineData("w.reason", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public async Task RunAsync_FailureTheWidgetNamesAPropertyFor_CarriesOnlyAPropertyOfItsOwn(string? named, string? expected)
    {
        // R7.12, DEC-157: a click on the failure opens the field; anything but the id of one of the widget's own properties opens the widget.
        var events = await new EngineHarness().RunAsync(Workflow([Node("c", "test.coded", new JsonObject { ["about"] = named })]), Token);

        Assert.Equal(expected, Assert.Single(events.OfType<WidgetFailed>()).Property);
    }

    [Theory]
    [InlineData("ACME042")]
    [InlineData("acme.ledger-closed_2")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345")]
    public async Task RunAsync_FailureCodeWithTheShapeOfACode_IsKept(string code)
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("c", "test.coded", new JsonObject { ["code"] = code })]), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal((code, null), (failed.Code, failed.Property));
        Assert.Equal(code, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
    }

    [Fact]
    public async Task RunAsync_UnexpectedFailure_ShowsAReferenceAndLogsTheDetails()
    {
        var harness = new EngineHarness();

        var events = await harness.RunAsync(Workflow([Node("f", "test.failing")]), Token);

        var failed = Assert.IsType<WidgetFailed>(events[2]);
        Assert.StartsWith("Failing failed unexpectedly (reference: ", failed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("internal detail", failed.Message, StringComparison.Ordinal);
        var logged = Assert.Single(harness.Logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.IsType<InvalidOperationException>(logged.Exception);
        Assert.Contains(failed.Message[^10..^2], logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_WidgetRunsPastTheTimeout_FailsWithTheTimeout()
    {
        var harness = new EngineHarness();
        await using var events = harness.Runner.RunAsync(Workflow([Node("w", "test.waiting")]), EngineHarness.WorkspaceId, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        harness.Time.Advance(TimeSpan.FromSeconds(120));

        Assert.True(await next);
        Assert.Equal("Waiting didn't finish within 120 seconds.", Assert.IsType<WidgetFailed>(events.Current).Message);
        Assert.Equal(IssueCodes.WidgetTimedOut, Assert.IsType<WidgetFailed>(events.Current).Code);
        Assert.True(await events.MoveNextAsync());
        var completed = Assert.IsType<RunCompleted>(events.Current);
        Assert.Equal(RunStatus.Failed, completed.Status);
        Assert.Equal(120_000, completed.ElapsedMilliseconds);
        Assert.False(await events.MoveNextAsync());
        Assert.Contains(harness.Logger.Entries, entry => entry.EventId.Id == 2003 && entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task RunAsync_CancelledWhileAWidgetRuns_EndsAsCancelled()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new EngineHarness();
        await using var events = harness.Runner.RunAsync(Workflow([Node("w", "test.waiting")]), EngineHarness.WorkspaceId, cancellation.Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        await cancellation.CancelAsync();

        Assert.True(await next);
        Assert.Equal(RunStatus.Cancelled, Assert.IsType<RunCompleted>(events.Current).Status);
        Assert.False(await events.MoveNextAsync());
    }

    [Fact]
    public async Task RunAsync_CancelledBetweenWidgets_EndsBeforeTheNextOne()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var harness = new EngineHarness();
        var workflow = Workflow([Node("a", "test.source"), Node("b", "test.source")]);
        await using var events = harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, cancellation.Token).GetAsyncEnumerator(Token);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await events.MoveNextAsync());
        }

        await cancellation.CancelAsync();

        Assert.True(await events.MoveNextAsync());
        Assert.Equal(RunStatus.Cancelled, Assert.IsType<RunCompleted>(events.Current).Status);
        Assert.False(await events.MoveNextAsync());
    }

    [Fact]
    public async Task RunAsync_MoreWidgetsThanARunAllows_FailsWithFch4007BeforeRunning()
    {
        var harness = new EngineHarness(new EngineOptions { MaxWidgetsPerRun = 1 });

        var events = await harness.RunAsync(Workflow([Node("a", "test.source"), Node("b", "test.source")]), Token);

        Assert.Equal(["run of main started", "run Failed"], events.Select(EngineHarness.Describe));
        var issue = Assert.Single(Assert.IsType<RunCompleted>(events[1]).Issues);
        Assert.Equal(IssueCodes.TooManyWidgets, issue.Code);
        Assert.Equal("widgets", issue.Path);
        Assert.Equal("The workflow has 2 widgets, but a run can have at most 1.", issue.Message);
    }

    [Fact]
    public async Task RunAsync_InvalidWorkflow_FailsWithItsIssuesBeforeRunning()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("a", "test.sourse")]), Token);

        Assert.Equal(["run of main started", "run Failed"], events.Select(EngineHarness.Describe));
        Assert.Equal(IssueCodes.UnknownWidgetType, Assert.Single(Assert.IsType<RunCompleted>(events[1]).Issues).Code);
    }

    [Fact]
    public async Task RunAsync_RequiredInputNotLinked_IsAnErrorOnARun()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("s", "test.sink")]), Token);

        var issue = Assert.Single(Assert.IsType<RunCompleted>(events[1]).Issues);
        Assert.Equal(IssueCodes.RequiredInputNotLinked, issue.Code);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
    }

    [Fact]
    public async Task RunAsync_Warnings_AreReportedWhenTheRunSucceeds()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("a", "test.source", new JsonObject { ["colour"] = "red" })]), Token);

        var completed = Assert.IsType<RunCompleted>(events[^1]);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.Equal(IssueCodes.UnknownProperty, Assert.Single(completed.Issues).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_UpstreamOutputUnsetOrNull_LeavesTheInputWithoutAValue(bool setNull)
    {
        var workflow = Workflow([Node("q", "test.quiet", new JsonObject { ["setNull"] = setNull }), Node("u", "test.upper")], ("q.text", "u.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(
            ["run of main started", "q started", "q succeeded", "u started", "u failed: The input \"Text\" has no value.", "run Failed"],
            events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_Widget_GetsTheWorkspaceItsIdAndTheServices()
    {
        var services = new ServiceCollection().AddSingleton(new Uri("http://localhost:11434")).AddWidgetService<Uri>().BuildServiceProvider();

        var events = await new EngineHarness(services: services).RunAsync(Workflow([Node("me", "test.who")]), Token);

        Assert.Equal("workspace-1/me http://localhost:11434/", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public void RunAsync_InvalidArguments_ThrowBeforeRunning()
    {
        var runner = new EngineHarness().Runner;

        Assert.Throws<ArgumentNullException>(() => runner.RunAsync(null!, EngineHarness.WorkspaceId, Token));
        Assert.Throws<ArgumentException>(() => runner.RunAsync(Workflow([]), " ", Token));
    }

    [Fact]
    public void Constructor_NullArguments_Throw()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var options = new EngineOptions();

        Assert.Throws<ArgumentNullException>(() => new WorkflowRunner(null!, services, options, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new WorkflowRunner(Catalog, null!, options, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new WorkflowRunner(Catalog, services, null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new WorkflowRunner(Catalog, services, options, null!));
    }

    [Theory]
    [InlineData(0, 120, 1000)]
    [InlineData(200, 0, 1000)]
    [InlineData(200, 120, 0)]
    public void Constructor_LimitBelowOne_Throws(int maxWidgets, int timeoutSeconds, int previewLength)
    {
        var options = new EngineOptions { MaxWidgetsPerRun = maxWidgets, WidgetTimeoutSeconds = timeoutSeconds, MaxPreviewLength = previewLength };

        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkflowRunner(Catalog, new ServiceCollection().BuildServiceProvider(), options, TimeProvider.System));
    }
}
