using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Step Inspector's model: step states, the console, issues and results as run events arrive.</summary>
public sealed class RunMonitorTests
{
    private readonly RunMonitor _monitor = new(id => id.ToUpperInvariant());

    [Fact]
    public void Start_AfterARun_ClearsItAndLogsTheRequest()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("a"));

        _monitor.Start("b");

        Assert.True(_monitor.IsRunning);
        Assert.Equal("b", _monitor.TargetWidgetId);
        Assert.Empty(_monitor.Steps);
        Assert.Equal("Run this step requested for B.", Assert.Single(_monitor.Console).Text);
    }

    [Fact]
    public void Apply_StepsWithTokens_LogsThemAndTheRunTotal()
    {
        _monitor.Start(null);

        _monitor.Apply(new WidgetSucceeded("llm", [], 1500) { Usage = new ModelUsage(1380, 32), Why = new StepWhy(StepWhyKind.NoEarlierRun) });
        _monitor.Apply(new WidgetSucceeded("result", [], 2));
        _monitor.Apply(new RunCompleted(RunStatus.Succeeded, [], 1600));

        Assert.Equal("LLM finished in 1500 ms. · 1,412 tokens", _monitor.Console.Single(line => line.Kind == LineKind.Finish && line.WidgetId == "llm").Text);
        Assert.Equal(1412, _monitor.TotalTokens);
        Assert.Equal("Run finished in 1600 ms. 1,412 tokens in all.", _monitor.Console[^1].Text);
    }

    [Fact]
    public void Apply_StepWithAWhy_LogsItForDevelopersUnderTheStep()
    {
        _monitor.Start(null);

        _monitor.Apply(new WidgetSucceeded("a", [], 3) { Why = new StepWhy(StepWhyKind.CacheOff) });

        var why = _monitor.Console[^1];
        Assert.Equal(("Ran: the run was started with reuse off, so nothing was reused and what this step keeps was rebuilt.", true, LineKind.Info), (why.Text, why.DeveloperOnly, why.Kind));
        Assert.Equal(_monitor.Console[^2].Indent + 1, why.Indent);
    }

    [Fact]
    public void Apply_FailedStep_KeepsItsTokensAndWhy()
    {
        _monitor.Start(null);

        _monitor.Apply(new WidgetFailed("llm", "Timed out.", null) { Usage = new ModelUsage(40, null), Why = new StepWhy(StepWhyKind.RunThisStep) });

        Assert.Equal(new ModelUsage(40, null), _monitor.StepOf("llm")!.Metrics.Usage);
        Assert.Equal(StepWhyKind.RunThisStep, Assert.Single(_monitor.Timeline).Metrics.Why!.Kind);
        Assert.EndsWith("· 40 tokens", _monitor.Console.Single(line => line.Kind == LineKind.Fail).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void SlowestAndCostliest_SeveralSteps_PickTheStepsThatRan()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetSucceeded("a", [], 900) { FromCache = true });
        _monitor.Apply(new WidgetSucceeded("b", [], 300) { Usage = new ModelUsage(10, 5) });
        _monitor.Apply(new WidgetSucceeded("c", [], 700) { Usage = new ModelUsage(2, 1) });

        Assert.Equal(("c", "b"), (_monitor.Slowest?.WidgetId, _monitor.Costliest?.WidgetId));
    }

    [Fact]
    public void SlowestAndCostliest_OneStep_MarkNothing()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetSucceeded("b", [], 300) { Usage = new ModelUsage(10, 5) });

        Assert.Equal((null, null, (long?)15), (_monitor.Slowest, _monitor.Costliest, _monitor.TotalTokens));
    }

    [Fact]
    public void Accepted_RunOverACap_HasItsIdAndSaysWhatItWaitsForUntilItStarts()
    {
        _monitor.Start(null);

        _monitor.Accepted("run-7", RunWaits.User);
        var waiting = (_monitor.RunId, _monitor.Waits, _monitor.Console[^1].Text);
        _monitor.Apply(new RunStarted("run-7", "main"));

        Assert.Equal(("run-7", RunWaits.User, "Waiting for a place. You have as many runs going as one person may. It starts when one of them ends."), waiting);
        Assert.Null(_monitor.Waits);
        Assert.Equal("run-7", _monitor.RunId);
    }

    [Fact]
    public void Accepted_RunThatStartsAtOnce_HasItsIdAndLogsNothing()
    {
        _monitor.Start(null);
        var lines = _monitor.Console.Count;

        _monitor.Accepted("run-7", null);

        Assert.Equal(("run-7", null), (_monitor.RunId, _monitor.Waits));
        Assert.Equal(lines, _monitor.Console.Count);
    }

    [Fact]
    public void Accepted_NoRunOrARunThatHasItsId_ChangesNothing()
    {
        _monitor.Accepted("run-1", RunWaits.Server);
        var idle = (_monitor.RunId, _monitor.Waits);
        _monitor.Start(null);
        _monitor.Apply(new RunStarted("run-7", "main"));

        _monitor.Accepted("run-8", RunWaits.Server);

        Assert.Equal((null, null), idle);
        Assert.Equal(("run-7", null), (_monitor.RunId, _monitor.Waits));
    }

    [Fact]
    public void Stop_WhileItWaitsForAPlace_ForgetsTheWait()
    {
        _monitor.Start(null);
        _monitor.Accepted("run-7", RunWaits.Workspace);

        _monitor.Stop("The run was cancelled.");

        Assert.Null(_monitor.Waits);
        Assert.False(_monitor.IsRunning);
    }

    [Theory]
    [InlineData(RunWaits.User, "You have as many runs going")]
    [InlineData(RunWaits.Workspace, "Your workspace has as many runs going")]
    [InlineData(RunWaits.Server, "The server runs as many runs")]
    [InlineData(RunWaits.UserControlled, "You have as many runs open that may wait for you")]
    [InlineData(RunWaits.WorkspaceControlled, "Your workspace has as many runs open that may wait")]
    [InlineData(RunWaits.ServerControlled, "The server has as many runs open that may wait")]
    [InlineData("something-new", "The server runs as many runs")]
    public void WaitsText_EachCap_SaysWhoseItIsAndWhenTheRunStarts(string waits, string expected)
    {
        var text = RunWaits.Text(waits);

        Assert.StartsWith(expected, text, StringComparison.Ordinal);
        Assert.EndsWith("It starts when one of them ends.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_PausedBeforeAWidget_MarksItPausedUntilResumed()
    {
        _monitor.Start(null);
        _monitor.Apply(new RunStarted("run-7", "main"));

        _monitor.Apply(new RunPaused("chat", WidgetBase.BreakpointBefore));
        var paused = (_monitor.Paused, _monitor.StepOf("chat")?.Status, _monitor.Console[^1].Text);
        _monitor.Apply(new RunResumed("chat", ResumeKind.StepOver));

        Assert.Equal("run-7", _monitor.RunId);
        Assert.Equal((new RunPaused("chat", WidgetBase.BreakpointBefore), StepStatus.Paused, "Paused before CHAT."), paused);
        Assert.Null(_monitor.Paused);
        Assert.Null(_monitor.StepOf("chat"));
        Assert.Equal("Stepping over CHAT.", _monitor.Console[^1].Text);
    }

    [Fact]
    public void Apply_PausedAtACheckpointInAnItem_SaysWhereAndRunsOnAfter()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("chat"));

        _monitor.Apply(new RunPaused("chat", "before-query") { Item = 1 });
        var text = _monitor.Console[^1].Text;
        _monitor.Apply(new RunResumed("chat", ResumeKind.Continue));

        Assert.Equal("Paused at CHAT's checkpoint \"before-query\" (item 2).", text);
        Assert.Equal(StepStatus.Running, _monitor.StepOf("chat")!.Status);
    }

    [Fact]
    public void Apply_RunCompletedWhilePaused_ClearsThePause()
    {
        _monitor.Start(null);
        _monitor.Apply(new RunPaused("chat", WidgetBase.BreakpointBefore));

        _monitor.Apply(new RunResumed("chat", ResumeKind.TimedOut));
        _monitor.Apply(new WidgetFailed("chat", "The run waited at a breakpoint for 15 minutes and was stopped.", null));
        _monitor.Apply(new RunCompleted(RunStatus.Cancelled, [], 900_000));

        Assert.Null(_monitor.Paused);
        Assert.Equal(StepStatus.Failed, _monitor.StepOf("chat")!.Status);
        Assert.Contains(_monitor.Console, entry => entry.Text == "Nobody answered in time at CHAT.");
    }

    [Fact]
    public void Stop_WhilePaused_CancelsThePausedStep()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("chat"));
        _monitor.Apply(new RunPaused("chat", "before-query"));

        _monitor.Stop(null);

        Assert.Null(_monitor.Paused);
        Assert.Equal(StepStatus.Cancelled, _monitor.StepOf("chat")!.Status);
    }

    [Fact]
    public void Apply_TraceRaised_IsAConsoleLineWithItsDetails()
    {
        _monitor.Start(null);

        _monitor.Apply(new TraceRaised("chat", TraceEntry.Create(TraceKind.Info, "Context pack: 2 things, 1 links.", new Dictionary<string, string> { ["pack"] = "- Customer" })));
        _monitor.Apply(new TraceRaised("chat", TraceEntry.Create(TraceKind.NeedsYou, "Waiting.")));

        var pack = _monitor.Console[^2];
        Assert.Equal(("chat", RunLevel.Info, "CHAT · Info: Context pack: 2 things, 1 links."), (pack.WidgetId, pack.Level, pack.Text));
        Assert.Equal("- Customer", pack.Details!["pack"]);
        Assert.Equal(RunLevel.Warning, _monitor.Console[^1].Level);
        Assert.Null(_monitor.Console[0].Details);
    }

    [Fact]
    public void Apply_Events_TagsEachLineWithItsKindAndIndent()
    {
        _monitor.Start(null);

        _monitor.Apply(new RunStarted("run-1", "main"));
        _monitor.Apply(new WidgetStarted("each"));
        _monitor.Apply(new IterationStarted("each", 0));
        _monitor.Apply(new WidgetStarted("chat"));
        _monitor.Apply(new TraceRaised("chat", TraceEntry.Create(TraceKind.Query, "Ran a query.")));
        _monitor.Apply(new TraceRaised("chat", TraceEntry.Create(TraceKind.Info, "Context pack.")));
        _monitor.Apply(new IterationCompleted("each", 0, RunStatus.Succeeded));
        _monitor.Apply(new TraceRaised("each", TraceEntry.Create(TraceKind.Decision, "Took 1 item.")));

        var lines = _monitor.Console.Skip(1).Select(line => (line.Kind, line.Indent, line.DeveloperOnly)).ToList();
        Assert.Equal(
            [
                (LineKind.Run, 0, false), (LineKind.Start, 1, false), (LineKind.Item, 1, false), (LineKind.Start, 2, false),
                (LineKind.Query, 3, false), (LineKind.Info, 3, true), (LineKind.Item, 1, false), (LineKind.Decision, 2, false),
            ],
            lines);
        Assert.Equal("Ran a query.", _monitor.Console[5].Message);
    }

    [Fact]
    public void Apply_SuccessfulRun_RecordsEveryStepResultAndTheConsole()
    {
        var changes = 0;
        _monitor.Changed += () => changes++;
        _monitor.Start(null);

        _monitor.Apply(new RunStarted("r", "main"));
        _monitor.Apply(new WidgetStarted("a"));
        _monitor.Apply(new WidgetSucceeded("a", [new OutputPreview("text", "text", "Hi")], 12) { Inputs = [new InputPreview("in", null, "x", "out", "text", 2, "Hi")] });
        _monitor.Apply(new WidgetStarted("b"));
        _monitor.Apply(new WidgetSucceeded("b", [], 0) { FromCache = true, Parameters = [new ParameterPreview("@p1", "{{item}}", "Acme")] });
        _monitor.Apply(new ResultPublished("b", "Greeting", "text", JsonSerializer.SerializeToElement("Hello")));
        _monitor.Apply(new ResultPublished("b", null, "documents", JsonSerializer.SerializeToElement(new[] { 1, 2 })));
        _monitor.Apply(new RunCompleted(RunStatus.Succeeded, [], 40));

        Assert.False(_monitor.IsRunning);
        Assert.Equal((RunStatus.Succeeded, 40L), (_monitor.Status, _monitor.ElapsedMilliseconds));
        var a = _monitor.StepOf("a")!;
        Assert.Equal((StepStatus.Succeeded, 12L, false), (a.Status, a.ElapsedMilliseconds, a.FromCache));
        Assert.Equal("Hi", Assert.Single(a.Inputs).Text);
        Assert.True(_monitor.StepOf("b")!.FromCache);
        Assert.Equal(new ParameterPreview("@p1", "{{item}}", "Acme"), Assert.Single(_monitor.StepOf("b")!.Parameters));
        Assert.Null(_monitor.StepOf("c"));
        Assert.Equal([("Greeting", "Hello"), (null, "[1,2]")], _monitor.Results.Select(result => (result.Title, result.Text)));
        Assert.Equal(
            [
                "Run requested.", "Run started.", "A started.", "A finished in 12 ms.", "B started.", "B reused its cached result.",
                "B published a result.", "B published a result.", "Run finished in 40 ms.",
            ],
            _monitor.Console.Select(entry => entry.Text));
        Assert.Equal(Enumerable.Range(1, 9), _monitor.Console.Select(entry => entry.Number));
        Assert.Equal(9, changes);
    }

    [Fact]
    public void Apply_FailureSkipAndIssues_ListsThemWithTheirLevels()
    {
        _monitor.Start(null);

        _monitor.Apply(new WidgetStarted("a"));
        _monitor.Apply(new WidgetFailed("a", "Broke.", "Fix it."));
        _monitor.Apply(new WidgetSkipped("b", "It needs A."));
        _monitor.Apply(new IssueRaised("c", ValidationIssue.Warning(IssueCodes.SourceFailedContinued, "Ran without A.", null)));
        _monitor.Apply(new IssueRaised("c", ValidationIssue.Info(IssueCodes.SlowStep, "Slow.", null)));
        _monitor.Apply(new RunCompleted(RunStatus.Failed, [ValidationIssue.Error(IssueCodes.CredentialNotFound, "No credential.", null)], 5));

        Assert.Equal((StepStatus.Failed, "Broke.", "Fix it."), (_monitor.StepOf("a")!.Status, _monitor.StepOf("a")!.Message, _monitor.StepOf("a")!.Recommendation));
        Assert.Equal((StepStatus.Skipped, "It needs A."), (_monitor.StepOf("b")!.Status, _monitor.StepOf("b")!.Message));
        Assert.Equal([null, "a", "c", "c"], _monitor.Issues.Select(issue => issue.Target?.WidgetId));
        Assert.Equal(
            [RunLevel.Info, RunLevel.Info, RunLevel.Error, RunLevel.Warning, RunLevel.Warning, RunLevel.Info, RunLevel.Error, RunLevel.Error],
            _monitor.Console.Select(entry => entry.Level));
        Assert.Equal("Run failed.", _monitor.Console[^1].Text);
    }

    [Fact]
    public void Apply_CancelledRun_SaysSo()
    {
        _monitor.Start(null);

        _monitor.Apply(new RunCompleted(RunStatus.Cancelled, [], 5));

        Assert.Equal("Run cancelled.", _monitor.Console[^1].Text);
    }

    [Theory]
    [InlineData(null, RunStatus.Cancelled, "Run cancelled.", RunLevel.Warning)]
    [InlineData("The server is gone.", RunStatus.Failed, "The server is gone.", RunLevel.Error)]
    public void Stop_WhileRunning_EndsTheRunningSteps(string? message, RunStatus status, string text, RunLevel level)
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("a"));

        _monitor.Stop(message);

        Assert.Equal(status, _monitor.Status);
        Assert.Equal(StepStatus.Cancelled, _monitor.StepOf("a")!.Status);
        Assert.Equal((text, level), (_monitor.Console[^1].Text, _monitor.Console[^1].Level));
    }

    [Fact]
    public void Stop_NotRunning_ChangesNothing()
    {
        _monitor.Stop("Late.");

        Assert.Null(_monitor.Status);
        Assert.Empty(_monitor.Console);
    }

    [Fact]
    public void Apply_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _monitor.Apply(null!));
    }

    [Fact]
    public void Apply_AnswerPublished_KeepsItAndShowsItsSources()
    {
        _monitor.Start(null);
        var answer = new Answer("Acme [1].", [new Citation(1, "Contracts", "acme.pdf", null, "Acme ends in 2027.")]);

        _monitor.Apply(new ResultPublished("chat", "Answer", "answer", JsonSerializer.SerializeToElement(answer, JsonSerializerOptions.Web)));

        var (widgetId, kept) = _monitor.LastAnswer!.Value;
        Assert.Equal(("chat", "Acme [1].", "Contracts/acme.pdf"), (widgetId, kept.Text, Assert.Single(kept.Citations).Source));
        Assert.Equal("Acme [1].\n\nSources:\n[1] Contracts/acme.pdf", Assert.Single(_monitor.Results).Text);
        _monitor.Start(null);
        Assert.Null(_monitor.LastAnswer);
    }

    [Fact]
    public void Apply_ChartPublished_KeepsItsSvgAndItsTextForm()
    {
        _monitor.Start(null);
        var chart = new Chart(new ChartSpec(ChartKind.Pie, "Shares", "name", "share", ["a"], [new ChartSeries("share", [1m])]), "<svg/>");

        _monitor.Apply(new ResultPublished("c", "Shares", "chart", JsonSerializer.SerializeToElement(chart, JsonSerializerOptions.Web)));
        _monitor.Apply(new ResultPublished("c", null, "chart", JsonSerializer.SerializeToElement("not a chart")));

        var (drawn, plain) = (_monitor.Results[0], _monitor.Results[1]);
        Assert.Equal(("image/svg+xml", "data:image/svg+xml;base64,PHN2Zy8+"), (drawn.Image?.MediaType, drawn.Image?.DataUri));
        Assert.StartsWith("Chart · pie · Shares", drawn.Text, StringComparison.Ordinal);
        Assert.Equal(("not a chart", null), (plain.Text, plain.Image));
    }

    [Fact]
    public void Apply_AnswerThatIsNotAnObject_IsShownAsText()
    {
        _monitor.Start(null);

        _monitor.Apply(new ResultPublished("chat", null, "answer", JsonSerializer.SerializeToElement("plain")));

        Assert.Null(_monitor.LastAnswer);
        Assert.Equal("plain", Assert.Single(_monitor.Results).Text);
    }

    [Fact]
    public void ChatConversation_History_HasOnlyAnsweredTurnsAndTheLatestOnes()
    {
        var chat = new ChatConversation();
        chat.Add(new ChatEntry("failed", null, null, "No index."));
        for (var turn = 0; turn < ChatRequestDto.MaxTurns + 2; turn++)
        {
            chat.Add(new ChatEntry($"q{turn}", "chat", new Answer(turn == 0 ? new string('a', ChatRequestDto.MaxTurnLength + 5) : $"a{turn}", []), null));
        }

        var history = chat.History;

        Assert.Equal(ChatRequestDto.MaxTurns, history.Count);
        Assert.Equal("q2", history[0].Question);
        Assert.All(history, turn => Assert.True(turn.Answer.Length <= ChatRequestDto.MaxTurnLength));
        chat.Clear();
        Assert.Empty(chat.Entries);
    }
    [Fact]
    public void Apply_NotTakenSkip_IsItsOwnStatusAndAnInfoLine()
    {
        _monitor.Start(null);

        _monitor.Apply(new WidgetSkipped("b", "The run went down another branch.") { Kind = SkipKind.NotTaken });

        Assert.Equal(StepStatus.NotTaken, _monitor.StepOf("b")!.Status);
        Assert.Equal(RunLevel.Info, _monitor.Console[^1].Level);
        Assert.Empty(_monitor.Issues);
    }

    [Fact]
    public void Apply_ForEachItems_KeepsEachItemsSteps()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("each"));

        for (var i = 0; i < 2; i++)
        {
            _monitor.Apply(new IterationStarted("each", i));
            _monitor.Apply(new WidgetStarted("line"));
            _monitor.Apply(i == 0 ? new WidgetSucceeded("line", [], 3) : new WidgetFailed("line", "Bad item.", null));
            _monitor.Apply(new IterationCompleted("each", i, i == 0 ? RunStatus.Succeeded : RunStatus.Failed));
        }

        _monitor.Apply(new WidgetSucceeded("each", [], 9));

        Assert.Equal([RunStatus.Succeeded, RunStatus.Failed], _monitor.Iterations.Select(item => item.Status));
        Assert.Equal([StepStatus.Succeeded, StepStatus.Failed], _monitor.Iterations.Select(item => item.Steps["line"].Status));
        Assert.All(_monitor.Iterations, item => Assert.False(item.Steps.ContainsKey("each")));
        Assert.Equal(StepStatus.Succeeded, _monitor.StepOf("each")!.Status);
    }

    [Fact]
    public void Apply_FrameWithItsOwnId_ShowsUnderItsOwner()
    {
        // The engine names the frame, not the widget that owns it; the second frame starts after the first one's steps.
        _monitor.Start(null);
        foreach (var (owner, frame, member) in new[] { ("each", "frame-1", "line"), ("rep", "frame-2", "draft") })
        {
            _monitor.Apply(new WidgetStarted(owner));
            for (var i = 0; i < 2; i++)
            {
                _monitor.Apply(new IterationStarted(frame, i));
                _monitor.Apply(new WidgetStarted(member));
                _monitor.Apply(new WidgetSucceeded(member, [], 3));
                _monitor.Apply(new IterationCompleted(frame, i, RunStatus.Succeeded));
            }

            _monitor.Apply(new WidgetSucceeded(owner, [], 9));
        }

        Assert.Equal(["each", "each", "rep", "rep"], _monitor.Iterations.Select(item => item.OwnerId));
        Assert.Contains(_monitor.Console, line => line.WidgetId == "each" && line.Text == "EACH: item 1 started.");
        Assert.DoesNotContain(_monitor.Console, line => line.Text.Contains("frame-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_RefusedRun_KeepsEachIssuesWidgetAndPrintsOneLineWithItsAdvice()
    {
        // R4.13, R4.14: an issue of a refused run shows on its card and under its field, and the terminal prints every
        // problem once with what to do, errors as errors.
        var document = new NeuRail.Core.Model.WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new NeuRail.Core.Model.WidgetNode { Id = "llm", Type = "t", Version = 1, Position = new NeuRail.Core.Model.Position(0, 0) }],
        };
        var monitor = new RunMonitor(id => id.ToUpperInvariant());
        monitor.Start(null);

        monitor.Apply(new RunCompleted(
            RunStatus.Failed,
            [
                ValidationIssue.Error(IssueCodes.CredentialNotFound, "The credential \"x\" doesn't exist.", "Pick another.").AtPath("widgets[0].properties.credential").In(document),
                ValidationIssue.Warning(IssueCodes.TooManyWidgets, "Too many widgets.").AtPath("widgets").In(document),
            ],
            0));

        var refused = Assert.Single(monitor.Refused);
        Assert.Equal(("llm", "credential"), (refused.Target?.WidgetId, refused.Target?.Property));
        Assert.Equal(["llm", null], monitor.Issues.Select(issue => issue.Target?.WidgetId));
        var lines = monitor.Console.Where(entry => entry.Kind == LineKind.Issue).ToList();
        Assert.Equal(
            [("llm", RunLevel.Error, "FCH5001: The credential \"x\" doesn't exist. Pick another."), (null, RunLevel.Warning, "FCH4007: Too many widgets.")],
            lines.Select(line => (line.WidgetId, line.Level, line.Text)));
        monitor.ClearRefused();
        Assert.Empty(monitor.Refused);
        Assert.Equal(2, monitor.Issues.Count);
    }

    [Fact]
    public void Apply_IssueAndFailure_PrintTheAdviceAndLogAnErrorAsAnError()
    {
        _monitor.Start(null);

        _monitor.Apply(new IssueRaised("a", ValidationIssue.Error(IssueCodes.FileNotKept, "The file wasn't kept.", "Free some space.")));
        _monitor.Apply(new WidgetFailed("a", "It broke.", "Try again."));

        Assert.Equal((RunLevel.Error, "FCH6011: The file wasn't kept. Free some space."), (_monitor.Console[^2].Level, _monitor.Console[^2].Text));
        Assert.Equal("A failed (FCH6012): It broke. Try again.", _monitor.Console[^1].Text);
    }

    [Fact]
    public void Apply_RefusedRunWithoutTheWorkflow_LeavesTheIssueOnTheWorkflow()
    {
        _monitor.Start(null);

        _monitor.Apply(new RunCompleted(RunStatus.Failed, [ValidationIssue.Error(IssueCodes.CredentialNotFound, "Gone.").AtPath("widgets[0].properties.credential")], 0));

        Assert.Empty(_monitor.Refused);
        Assert.Null(Assert.Single(_monitor.Issues).Target);
    }

    [Fact]
    public void Apply_FailureWithACode_ShowsUnderThatCode()
    {
        // R4.15: the browser no longer invents a code for a failure.
        _monitor.Start(null);

        _monitor.Apply(new WidgetFailed("a", "The file is gone.", "Make it again.") { Code = IssueCodes.FileLinkBroken });

        var issue = Assert.Single(_monitor.Issues);
        Assert.Equal(("a", IssueCodes.FileLinkBroken, IssueSeverity.Error), (issue.Target?.WidgetId, issue.Code, issue.Severity));
        Assert.Equal("A failed (FCH6010): The file is gone. Make it again.", _monitor.Console[^1].Text);
    }

    [Theory]
    [InlineData("query")]
    [InlineData(null)]
    public void Apply_Failure_IsAboutThePropertyItNames(string? property)
    {
        // R7.12: the Issues tab and the terminal line open the field; a failure about no field opens the step, as before.
        _monitor.Start(null);

        _monitor.Apply(new WidgetFailed("a", "No such variable.", null) { Code = IssueCodes.VariableNotFound, Property = property });

        var target = new IssueTarget { WidgetId = "a", Property = property };
        Assert.Equal(target, Assert.Single(_monitor.Issues).Target);
        Assert.Equal(property is null ? null : target, _monitor.Console[^1].Target);
    }

    [Fact]
    public void Apply_FailureStoredBeforeCodes_ReadsAsAPlainWidgetFailure()
    {
        // A run stored before failures carried codes still replays (R4.15).
        var stored = JsonSerializer.Deserialize<RunEvent>("""{"type":"widgetFailed","widgetId":"a","message":"It broke.","recommendation":null}""", JsonSerializerOptions.Web)!;
        _monitor.Start(null);

        _monitor.Apply(stored);

        Assert.Equal(IssueCodes.WidgetFailure, Assert.Single(_monitor.Issues).Code);
        Assert.Equal(StepStatus.Failed, _monitor.StepOf("a")!.Status);
    }

    [Fact]
    public void Apply_RefusalRaisedAsAnIssueToo_ShowsOnce()
    {
        // The engine raises a refusal as an issue and as the failure; the card lists the problem once (R4.13).
        _monitor.Start(null);

        _monitor.Apply(new IssueRaised("a", ValidationIssue.Error(IssueCodes.RequirementMissing, "A: gpu is missing.", "Install gpu.")));
        _monitor.Apply(new WidgetFailed("a", "A: gpu is missing.", "Install gpu.") { Code = IssueCodes.RequirementMissing });

        Assert.Single(_monitor.Issues);
    }

    [Fact]
    public void Apply_FailureWithAnotherIssueOfItsCode_KeepsBoth()
    {
        _monitor.Start(null);

        _monitor.Apply(new IssueRaised("a", ValidationIssue.Error(IssueCodes.FileNotKept, "The deck wasn't kept.")));
        _monitor.Apply(new WidgetFailed("a", "The handout wasn't kept.", null) { Code = IssueCodes.FileNotKept });

        Assert.Equal(2, _monitor.Issues.Count);
    }
}
