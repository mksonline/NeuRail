using NeuRail.Core.Data;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>The run lifecycle the engine owns (DEC-044): combining links, failed sources, the step cache, Run this step, quotas, redaction and recommendations.</summary>
public sealed class WorkflowRunnerLifecycleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WidgetNode Source(string id, string value) => Node(id, "test.source", new JsonObject { ["value"] = value });

    private static WidgetNode Flaky(string id, bool fail = true) => Node(id, "test.flaky", new JsonObject { ["fail"] = fail });

    private static async Task<object?> PublishedAsync(WorkflowDocument workflow) =>
        Assert.Single((await new EngineHarness().RunAsync(workflow, Token)).OfType<ResultPublished>()).Value;

    [Fact]
    public async Task RunAsync_Concatenate_JoinsTextIntoOneValue()
    {
        var workflow = Workflow(
            [Source("a", "A"), Source("b", "B"), Node("j", "test.join").WithInput("parts", InputCombine.Concatenate), Node("s", "test.sink")],
            ("a.text", "j.parts"), ("b.text", "j.parts"), ("j.text", "s.text"));

        Assert.Equal("A\n\nB", await PublishedAsync(workflow));
    }

    [Fact]
    public async Task RunAsync_MergeByName_JoinsValuesThatShareAName()
    {
        var workflow = WorkflowOf(
            [Source("a", "A"), Source("b", "B"), Source("c", "C"), Node("j", "test.join").WithInput("parts", InputCombine.MergeByName), Node("s", "test.sink")],
            new Link("a.text", "j.parts") { Name = "x" },
            new Link("b.text", "j.parts") { Name = "x" },
            new Link("c.text", "j.parts"),
            new Link("j.text", "s.text"));

        Assert.Equal("A\n\nB + C", await PublishedAsync(workflow));
    }

    [Fact]
    public async Task RunAsync_ZipOnText_KeepsTheValuesApart()
    {
        var workflow = Workflow(
            [Source("a", "A"), Source("b", "B"), Node("j", "test.join").WithInput("parts", InputCombine.Zip), Node("s", "test.sink")],
            ("a.text", "j.parts"), ("b.text", "j.parts"), ("j.text", "s.text"));

        Assert.Equal("A + B", await PublishedAsync(workflow));
    }

    [Theory]
    [InlineData(null, "a.md,b.txt | a.md,b.txt")]
    [InlineData(InputCombine.Concatenate, "a.md,b.txt,a.md,b.txt")]
    [InlineData(InputCombine.Zip, "a.md,a.md,b.txt,b.txt")]
    [InlineData(InputCombine.MergeByName, "a.md,b.txt | a.md,b.txt")]
    public async Task RunAsync_ListsIntoOneInput_CombineAsTheInputSays(InputCombine? combine, string expected)
    {
        var workflow = Workflow(
            [Node("d1", "test.documents"), Node("d2", "test.documents"), Node("c", "test.collect").WithInput("documents", combine)],
            ("d1.documents", "c.documents"), ("d2.documents", "c.documents"));

        Assert.Equal(expected, await PublishedAsync(workflow));
    }

    [Fact]
    public async Task RunAsync_ZipOneList_LeavesItAsItIs()
    {
        var workflow = Workflow([Node("d", "test.documents"), Node("c", "test.collect").WithInput("documents", InputCombine.Zip)], ("d.documents", "c.documents"));

        Assert.Equal("a.md,b.txt", await PublishedAsync(workflow));
    }

    [Fact]
    public async Task RunAsync_NamedLinks_ReachTheWidgetByName()
    {
        var workflow = WorkflowOf(
            [Source("a", "A"), Source("b", "B"), Source("c", "C"), Node("n", "test.named")],
            new Link("a.text", "n.parts") { Name = "who" },
            new Link("b.text", "n.parts") { Name = "who" },
            new Link("c.text", "n.parts"));

        Assert.Equal("who=A\n\nB", await PublishedAsync(workflow));
    }

    [Fact]
    public async Task RunAsync_SourceFailsIntoAContinueInput_RunsOnWithAWarning()
    {
        var workflow = Workflow(
            [Flaky("f"), Source("a", "A"), Node("j", "test.join").WithInput("parts", ifSourceFails: SourceFailure.Continue), Node("s", "test.sink")],
            ("f.text", "j.parts"), ("a.text", "j.parts"), ("j.text", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(
            [
                "run of main started", "f started", "f failed: Flaky failed.", "a started", "a succeeded: text=A",
                "j FCH4008", "j started", "j succeeded: text=A", "s started", "s succeeded", "s published text \"Result\": A",
                "run Succeeded",
            ],
            events.Select(EngineHarness.Describe));
        var warning = Assert.Single(events.OfType<IssueRaised>()).Issue;
        Assert.Equal(IssueSeverity.Warning, warning.Severity);
        Assert.Equal("Join ran without Flaky, which failed.", warning.Message);
    }

    [Fact]
    public async Task RunAsync_SourceFailsIntoAWaitInput_SkipsTheWidgetsThatNeedItAndFails()
    {
        var workflow = Workflow(
            [Flaky("f"), Source("a", "A"), Node("j", "test.join").WithInput("parts", ifSourceFails: SourceFailure.Continue), Node("u", "test.upper"), Node("s", "test.sink")],
            ("f.text", "j.parts"), ("a.text", "j.parts"), ("f.text", "u.text"), ("u.upper", "s.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Equal(
            [
                "run of main started", "f started", "f failed: Flaky failed.", "a started", "a succeeded: text=A",
                "j FCH4008", "j started", "j succeeded: text=A", "j published text \"\": A",
                "u skipped: It needs Flaky, which failed or was skipped.",
                "s skipped: It needs Upper, which failed or was skipped.",
                "run Failed",
            ],
            events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_SourceSucceeds_RaisesNoContinueWarning()
    {
        var workflow = Workflow(
            [Flaky("f", fail: false), Node("u", "test.upper").WithInput("text", ifSourceFails: SourceFailure.Continue)], ("f.text", "u.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        Assert.Empty(events.OfType<IssueRaised>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_StepAfterARun_ShowsItsInputs()
    {
        var workflow = Workflow([Source("a", "Hello"), Node("u", "test.upper")], ("a.text", "u.text"));

        var events = await new EngineHarness().RunAsync(workflow, Token);

        var upper = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "u");
        Assert.Equal(new InputPreview("text", null, "a", "text", "text", 5, "Hello"), Assert.Single(upper.Inputs));
        Assert.False(upper.FromCache);
    }

    [Fact]
    public async Task RunAsync_SameStepsAgain_ReusesTheCachedSteps()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Source("a", "Hello"), Node("u", "test.upper"), Node("s", "test.sink")], ("a.text", "u.text"), ("u.upper", "s.text"));
        await harness.RunAsync(workflow, Token);

        var events = await harness.RunAsync(workflow, Token);

        Assert.Equal(
            [
                "run of main started", "a started", "a succeeded from cache: text=Hello", "u started", "u succeeded from cache: upper=HELLO",
                "s started", "s succeeded from cache", "s published text \"Result\": HELLO", "run Succeeded",
            ],
            events.Select(EngineHarness.Describe));
        Assert.Equal(3, harness.Cache.Count);
    }

    [Fact]
    public async Task RunAsync_WithoutTheCache_RunsEveryStepAndStillStoresThem()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Source("a", "Hello"), Node("u", "test.upper")], ("a.text", "u.text"));
        await harness.RunAsync(workflow, Token);

        var events = await harness.RunAsync(workflow, RunOptions.Default with { UseCache = false }, Token);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.False(step.FromCache));
        Assert.Equal(2, harness.Cache.Count);
    }

    [Fact]
    public async Task RunAsync_ChangedProperty_RunsThatStepAndTheStepsAfterIt()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Workflow([Source("a", "Hello"), Node("u", "test.upper"), Source("b", "Same")], ("a.text", "u.text")), Token);

        var events = await harness.RunAsync(Workflow([Source("a", "Bye"), Node("u", "test.upper"), Source("b", "Same")], ("a.text", "u.text")), Token);

        Assert.Equal(["a:False", "u:False", "b:True"], events.OfType<WidgetSucceeded>().Select(step => $"{step.WidgetId}:{step.FromCache}"));
    }

    [Fact]
    public async Task RunAsync_AnotherWorkspace_DoesNotSeeTheCachedSteps()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Source("a", "Hello")]);
        await harness.RunAsync(workflow, Token);

        var events = await harness.RunAsync(workflow, RunOptions.Default, Token, "workspace-2");

        Assert.False(Assert.Single(events.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_CachedStepOlderThanItsLifetime_RunsAgain()
    {
        var harness = new EngineHarness(new EngineOptions { StepCacheMinutes = 30 });
        var workflow = Workflow([Source("a", "Hello")]);
        await harness.RunAsync(workflow, Token);
        harness.Time.Advance(TimeSpan.FromMinutes(30));

        var events = await harness.RunAsync(workflow, Token);

        Assert.False(Assert.Single(events.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_CacheFull_DropsTheOldestStep()
    {
        var harness = new EngineHarness(new EngineOptions { StepCacheSize = 1 });
        await harness.RunAsync(Workflow([Source("a", "A"), Source("b", "B")]), Token);

        Assert.Equal(1, harness.Cache.Count);

        var newest = await harness.RunAsync(Workflow([Source("b", "B")]), Token);
        var oldest = await harness.RunAsync(Workflow([Source("a", "A")]), Token);

        Assert.True(Assert.Single(newest.OfType<WidgetSucceeded>()).FromCache);
        Assert.False(Assert.Single(oldest.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_TargetStep_RunsItAndWhatItNeedsWithCachedInputs()
    {
        var harness = new EngineHarness();
        var workflow = Workflow(
            [Source("a", "Hello"), Node("u", "test.upper"), Node("s", "test.sink"), Source("b", "Other")],
            ("a.text", "u.text"), ("u.upper", "s.text"));
        await harness.RunAsync(workflow, Token);

        var events = await harness.RunAsync(workflow, new RunOptions { TargetWidgetId = "u" }, Token);

        Assert.Equal(
            ["run of main started", "a started", "a succeeded from cache: text=Hello", "u started", "u succeeded: upper=HELLO", "run Succeeded"],
            events.Select(EngineHarness.Describe));
    }

    [Fact]
    public void RunAsync_TargetNotInTheWorkflow_Throws()
    {
        var runner = new EngineHarness().Runner;

        var exception = Assert.Throws<ArgumentException>(() => runner.RunAsync(Workflow([Source("a", "A")]), EngineHarness.WorkspaceId, new RunOptions { TargetWidgetId = "zz" }, Token));

        Assert.Equal("options", exception.ParamName);
        Assert.Throws<ArgumentNullException>(() => runner.RunAsync(Workflow([]), EngineHarness.WorkspaceId, null!, Token));
    }

    [Fact]
    public async Task RunAsync_OutputOverTheQuota_FailsTheStep()
    {
        var events = await new EngineHarness(new EngineOptions { MaxOutputCharacters = 5 }).RunAsync(Workflow([Source("a", "Hello world")]), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal("Source produced 11 characters on \"text\", but a step may send at most 5.", failed.Message);
        Assert.Equal("Give it a smaller input, or ask an administrator to raise the limit on a widget's output.", failed.Recommendation);
    }

    [Fact]
    public async Task RunAsync_DocumentsOverTheQuota_FailsTheStep()
    {
        var events = await new EngineHarness(new EngineOptions { MaxOutputCharacters = 3 }).RunAsync(Workflow([Node("d", "test.documents")]), Token);

        Assert.Equal("Documents produced 4 characters on \"documents\", but a step may send at most 3.", Assert.Single(events.OfType<WidgetFailed>()).Message);
    }

    [Fact]
    public async Task RunAsync_TableOverTheQuota_FailsTheStep()
    {
        var events = await new EngineHarness(new EngineOptions { MaxOutputCharacters = 10 }).RunAsync(Workflow([Node("t", "test.table")]), Token);

        Assert.Equal("Table produced 44 characters on \"table\", but a step may send at most 10.", Assert.Single(events.OfType<WidgetFailed>()).Message);
    }

    [Theory]
    [InlineData("key sk-abcdefghijklmnopqrstuvwx here")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwx here")]
    [InlineData("aws AKIAABCDEFGHIJKLMNOP here")]
    [InlineData("token ghp_abcdefghijklmnopqrstuvwxyz0123456789 here")]
    [InlineData("slack xoxb-1234567890-abcdef here")]
    [InlineData("google AIzaSyA1234567890abcdefghijklmnopqrstuv here")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIE\n-----END RSA PRIVATE KEY----- here")]
    public async Task RunAsync_SecretInText_IsRedactedInPreviewsAndResults(string text)
    {
        var events = await new EngineHarness().RunAsync(Workflow([Source("a", text), Node("s", "test.sink")], ("a.text", "s.text")), Token);

        var preview = Assert.Single(events.OfType<WidgetSucceeded>().First().Outputs).Text;
        Assert.EndsWith("[redacted] here", preview, StringComparison.Ordinal);
        Assert.Equal(preview, Assert.Single(events.OfType<ResultPublished>()).Value);
        Assert.Equal(preview, events.OfType<WidgetSucceeded>().Last().Inputs.Single().Text);
    }

    [Fact]
    public async Task RunAsync_SecretInAPublishedChart_IsRedactedInItsTextAndSvg()
    {
        var chart = Assert.IsType<Chart>(await PublishedAsync(Workflow(
            [Source("a", "key sk-abcdefghijklmnopqrstuvwx"), Node("c", "test.chart")], ("a.text", "c.text"))));

        Assert.All(
            [chart.Spec.Title, chart.Spec.XLabel, chart.Spec.YLabel, chart.Spec.Labels.Single(), chart.Spec.Series.Single().Name],
            text => Assert.Equal("key [redacted]", text));
        Assert.Equal("<svg><title>key [redacted]</title></svg>", chart.Svg);
    }

    [Fact]
    public async Task RunAsync_SecretInText_ReachesTheNextWidgetUnchanged()
    {
        var events = await new EngineHarness().RunAsync(
            Workflow([Source("a", "key sk-abcdefghijklmnopqrstuvwx"), Node("u", "test.upper")], ("a.text", "u.text")), Token);

        Assert.Equal("KEY SK-ABCDEFGHIJKLMNOPQRSTUVWX", Assert.Single(events.OfType<WidgetSucceeded>().Last().Outputs).Text);
    }

    [Fact]
    public async Task RunAsync_PlainText_IsNotRedacted()
    {
        Assert.Equal("ask sk- and skeleton keys", await PublishedAsync(Workflow([Source("a", "ask sk- and skeleton keys"), Node("s", "test.sink")], ("a.text", "s.text"))));
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public async Task RunAsync_SlowStep_RecommendsSomethingFaster(int seconds, bool expected)
    {
        var events = await new EngineHarness(new EngineOptions { SlowStepSeconds = 30, WidgetTimeoutSeconds = 120 })
            .RunAsync(Workflow([Node("w", "test.slow", new JsonObject { ["seconds"] = seconds })]), Token);

        Assert.Equal(expected, events.OfType<IssueRaised>().Any(raised => raised.Issue is { Code: IssueCodes.SlowStep, Severity: IssueSeverity.Info }));
    }

    [Fact]
    public async Task RunAsync_SlowStepFromCache_IsNotSlow()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("w", "test.slow", new JsonObject { ["seconds"] = 40 })]);
        await harness.RunAsync(workflow, Token);

        var events = await harness.RunAsync(workflow, Token);

        Assert.Empty(events.OfType<IssueRaised>());
    }

    [Fact]
    public async Task RunAsync_EmptyOutput_WarnsAfterTheStep()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("j", "test.join")]), Token);

        Assert.Equal(["run of main started", "j started", "j succeeded: text=", "j FCH6002", "run Succeeded"], events.Select(EngineHarness.Describe));
        Assert.Equal(IssueSeverity.Warning, Assert.Single(events.OfType<IssueRaised>()).Issue.Severity);
    }

    [Fact]
    public async Task RunAsync_OutputWithNoTextForm_IsNotEmpty()
    {
        // A Data Table's Source has no text form; its empty text isn't an empty output (M12e).
        var events = await new EngineHarness().RunAsync(Workflow([Node("d", "test.table-source")]), Token);

        Assert.Contains(events, runEvent => runEvent is WidgetSucceeded { WidgetId: "d" });
        Assert.DoesNotContain(events.OfType<IssueRaised>(), raised => raised.Issue.Code == IssueCodes.EmptyOutput);
    }

    [Fact]
    public async Task RunAsync_CitedTableWithEmptyValues_CountsThemInAWarning()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("t", "test.table", new JsonObject { ["cited"] = true })]), Token);

        var issue = Assert.Single(events.OfType<IssueRaised>()).Issue;
        Assert.Equal((IssueCodes.EmptyCitedValues, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Contains("3 of 6 values in \"Contracts\" came back empty", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_AddedColumnWithEmptyResults_CountsThemInAWarning()
    {
        // Calculate's empty-results warning (M12-Q6, M12e): only the column the step added counts, not the input's empty cells.
        var events = await new EngineHarness().RunAsync(Workflow([Node("t", "test.table"), Node("d", "test.double")], ("t.table", "d.table")), Token);

        var issue = Assert.Single(events.OfType<IssueRaised>()).Issue;
        Assert.Equal((IssueCodes.EmptyResults, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Contains("1 of 2 results in \"Doubled\" are empty", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_TableWithoutSources_IsNotCounted()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("t", "test.table")]), Token);

        Assert.Empty(events.OfType<IssueRaised>());
    }

    [Theory]
    [InlineData("Write a cheerful one-line hello.", true)]
    [InlineData("Too short to say.", false)]
    public async Task RunAsync_OutputThatRepeatsTheInput_SuggestsARealModel(string text, bool expected)
    {
        var events = await new EngineHarness().RunAsync(Workflow([Source("a", text), Node("j", "test.join")], ("a.text", "j.parts")), Token);

        Assert.Equal(expected, events.OfType<IssueRaised>().Any(raised => raised.WidgetId == "j" && raised.Issue.Code == IssueCodes.OutputRepeatsInput));
    }

    [Fact]
    public async Task RunAsync_OutputMuchLongerThanItsInput_IsNotARepeat()
    {
        var events = await new EngineHarness().RunAsync(
            Workflow([Source("p", "A long prefix that adds text: "), Source("a", "Write a cheerful one-line hello."), Node("j", "test.join")],
                ("p.text", "j.prefix"), ("a.text", "j.parts")),
            Token);

        Assert.Empty(events.OfType<IssueRaised>());
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1_000, 0)]
    public void Constructor_RunLimitBelowOne_Throws(int maxOutput, int slowSeconds)
    {
        var options = new EngineOptions { MaxOutputCharacters = maxOutput, SlowStepSeconds = slowSeconds };

        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkflowRunner(Catalog, new ServiceCollection().BuildServiceProvider(), options, TimeProvider.System));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(500, 0)]
    public void StepCache_LimitBelowOne_Throws(int size, int minutes)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new StepCache(TimeProvider.System, new EngineOptions { StepCacheSize = size, StepCacheMinutes = minutes }));
    }

    [Fact]
    public void StepCache_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new StepCache(null!, new EngineOptions()));
        Assert.Throws<ArgumentNullException>(() => new StepCache(TimeProvider.System, null!));
    }
}
