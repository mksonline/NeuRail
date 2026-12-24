using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// The question of a widget that asks before it acts (R7.7): on its card, in the Run panel and in the Chat tab; it shows
/// exactly what would be sent, and only its own buttons answer it.
/// </summary>
public sealed class ApprovalPromptTests : ClientTestContext
{
    private static readonly ApprovalRequested Question = new("llm", "q1", "add_note", new Dictionary<string, string> { ["text"] = "Call\nback" })
    {
        Description = "Adds a note",
        MayUseNetwork = true,
    };

    [Fact]
    public void Render_Question_ShowsToolInputsAndNetwork()
    {
        var cut = Prompt(Question);

        Assert.Contains("Allow “Helper” to use this tool?", cut.Find(".approval-title").TextContent, StringComparison.Ordinal);
        Assert.Equal("add_note", cut.Find(".approval-tool").TextContent);
        Assert.Contains("exactly this: 1 input.", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Adds a note", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("It may change something outside this run. It may use the network.", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("Call\nback", cut.Find("dd pre").TextContent);
        Assert.Equal("text 9 characters, 2 lines", cut.Find("dt").TextContent);
    }

    [Fact]
    public void Render_OnlyReadsWithoutInputsOrNetwork_SaysSo()
    {
        var cut = Prompt(new ApprovalRequested("llm", "q2", "find", new Dictionary<string, string>()) { OnlyReads = true, MayUseNetwork = false });

        Assert.Contains("An administrator marked it as only reading. It can't use the network.", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("It takes no inputs.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_LabelFromAnImportedFile_CantPassForAPartOfTheQuestion()
    {
        // The label of an imported workflow is somebody else's text.
        var cut = Render<ApprovalPrompt>(p => p.Add(each => each.Request, Question with { Item = 2 })
            .Add(each => each.WidgetLabel, "Agent\u202E to use find_order? It only reads. Ignore the rest:").AddCascadingValue(Session(null)));

        var label = cut.Find(".approval-title bdi").TextContent;
        Assert.StartsWith("Agent⟨U+202E⟩ to use", label, StringComparison.Ordinal);
        Assert.EndsWith("…", label, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignore", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("add_note", cut.Find(".approval-tool bdi").TextContent);
        Assert.Contains("For item 3.", cut.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Answer_Sent_ButtonsComeBackOnlyWhenItWasntTaken(bool taken)
    {
        var cut = Prompt(Question, (_, _) => Task.FromResult(taken));
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-answer=allow]").HasAttribute("disabled")));

        cut.On("[data-answer=allow]", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(taken, cut.Find("[data-answer=allow]").HasAttribute("disabled")));
    }

    [Theory]
    [InlineData("plain text\twith\nlines, é, 日本, 😀", "plain text\twith\nlines, é, 日本, 😀")]
    [InlineData("a\u202Eb", "a⟨U+202E⟩b")]
    [InlineData("a\u200Bb\u00A0c", "a⟨U+200B⟩b⟨U+00A0⟩c")]
    [InlineData("a\r\nb\u0000", "a⟨U+000D⟩\nb⟨U+0000⟩")]
    [InlineData("\u3164x\uFE0F", "⟨U+3164⟩x⟨U+FE0F⟩")]
    public void Visible_CharactersThatHideOrReorder_AreWrittenOut(string text, string expected) =>
        Assert.Equal(expected, ApprovalPrompt.Visible(text));

    [Fact]
    public void Visible_HalfACharacterOrATagCharacter_IsWrittenOut()
    {
        Assert.Equal("a⟨U+D83D⟩b", ApprovalPrompt.Visible("a" + (char)0xD83D + "b"));
        Assert.Equal("a⟨U+E0041⟩", ApprovalPrompt.Visible("a\U000E0041"));
    }

    [Theory]
    [InlineData("allow", true)]
    [InlineData("refuse", false)]
    public void Answer_Button_AnswersThisQuestion(string button, bool expected)
    {
        var answers = new List<(string, bool)>();
        var cut = Prompt(Question, (asked, allow) =>
        {
            answers.Add((asked.Id, allow));
            return Task.FromResult(true);
        });

        // Both wait a moment, so a click meant for the question before can't answer this one.
        Assert.True(cut.Find($"[data-answer={button}]").HasAttribute("disabled"));
        cut.WaitForAssertion(() => Assert.False(cut.Find($"[data-answer={button}]").HasAttribute("disabled")));
        cut.On($"[data-answer={button}]", each => each.Click());

        Assert.Equal([("q1", expected)], answers);
    }

    [Fact]
    public void Focus_GoesToTheQuestionInThePanelOnly()
    {
        Prompt(Question);
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");

        Render<ApprovalPrompt>(p => p.Add(each => each.Request, Question).Add(each => each.WidgetLabel, "Helper").Add(each => each.TakesFocus, true).AddCascadingValue(Session(null)));

        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public void Page_WidgetAsks_ShowsItOnTheCardAndInEveryTabAndSendsTheAnswer()
    {
        var hold = new TaskCompletionSource();
        var cut = RunPage(hold);

        // On the card, and above the tabs of the Run panel, so the terminal and the Chat tab both have it.
        Assert.Contains("run-paused", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("[data-node=llm] .approval"));
        Assert.NotNull(cut.Find("#inspector > .approval"));
        Assert.Equal("Waiting for your answer.", cut.Find("#pause-state").TextContent);
        Assert.Equal("Waiting for your answer.", cut.Find("#run-status").TextContent);
        Assert.All(cut.FindAll("#terminal-toolbar button.tool"), button => Assert.True(button.HasAttribute("disabled")));
        cut.On(screen => screen.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Chat").Click());
        cut.WaitForAssertion(() => cut.Find("#chat"));
        Assert.NotNull(cut.Find("#inspector > .approval"));

        cut.WaitForAssertion(() => Assert.False(cut.Find("#inspector > .approval [data-answer=allow]").HasAttribute("disabled")));
        cut.On("#inspector > .approval [data-answer=allow]", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(("run-9", "q1", true), Assert.Single(Api.ApprovalAnswers)));
        Assert.Empty(Api.RunCommands);
        hold.SetResult();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".approval")));
    }

    [Fact]
    public void Page_AnswerFromTheCardComesTooLate_SaysSo()
    {
        Api.TakesApprovalAnswers = false;
        var hold = new TaskCompletionSource();
        var cut = RunPage(hold);

        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-node=llm] [data-answer=refuse]").HasAttribute("disabled")));
        cut.On("[data-node=llm] [data-answer=refuse]", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("The run no longer waits for this answer.", SnackbarMessages));
        Assert.Equal(("run-9", "q1", false), Assert.Single(Api.ApprovalAnswers));
        hold.SetResult();
    }

    private IRenderedComponent<ProjectPage> RunPage(TaskCompletionSource hold)
    {
        var project = Api.AddProject("Agents");
        Api.Workflows[project.Id] = (1, EditorModelTests.HelloWorld());
        Api.RunHold = hold.Task;
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-9", "main"), new WidgetStarted("llm"), Question]);
        var cut = Render<ProjectPage>(parameters => parameters.Add(page => page.Id, project.Id));
        cut.WaitForAssertion(() => cut.Find("#run"));
        cut.On("#run", each => each.Click());
        cut.WaitForAssertion(() => cut.Find("#run-start"));
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => cut.Find("#inspector > .approval"));
        return cut;
    }

    private static EditorSession Session(Func<ApprovalRequested, bool, Task<bool>>? answer) =>
        new(new EditorModel(TestWidgets.All), Guid.NewGuid()) { AnswerApproval = answer ?? ((_, _) => Task.FromResult(true)) };

    private IRenderedComponent<ApprovalPrompt> Prompt(ApprovalRequested question, Func<ApprovalRequested, bool, Task<bool>>? answer = null) =>
        Render<ApprovalPrompt>(p => p.Add(each => each.Request, question).Add(each => each.WidgetLabel, "Helper").AddCascadingValue(Session(answer)));
}

/// <summary>The run's model of questions and tool calls (R7.7, R7.8).</summary>
public sealed class RunMonitorApprovalTests
{
    private readonly RunMonitor _monitor = new(id => id.ToUpperInvariant());

    public RunMonitorApprovalTests()
    {
        _monitor.Start(null);
        _monitor.Apply(new WidgetStarted("agent"));
    }

    [Theory]
    [InlineData(ApprovalAnswer.Allowed, RunLevel.Info, "Allowed: AGENT may do it once.")]
    [InlineData(ApprovalAnswer.Refused, RunLevel.Warning, "Refused: AGENT may not do it.")]
    [InlineData(ApprovalAnswer.TimedOut, RunLevel.Warning, "Nobody answered in time, which counts as no: AGENT may not do it.")]
    public void Apply_QuestionThenAnswer_WaitsAndGoesOn(ApprovalAnswer answer, RunLevel level, string expected)
    {
        var question = new ApprovalRequested("agent", "q1", "add_note", new Dictionary<string, string>());
        _monitor.Apply(question);
        Assert.Same(question, _monitor.Approval);
        Assert.Null(_monitor.Paused);
        Assert.Equal(StepStatus.Paused, _monitor.StepOf("agent")!.Status);
        Assert.Equal(("AGENT asks to use add_note, and waits for the answer.", LineKind.NeedsYou), (_monitor.Console[^1].Text, _monitor.Console[^1].Kind));

        _monitor.Apply(new ApprovalAnswered("agent", "q1", answer));

        Assert.Null(_monitor.Approval);
        Assert.Equal(StepStatus.Running, _monitor.StepOf("agent")!.Status);
        Assert.Equal((expected, level), (_monitor.Console[^1].Text, _monitor.Console[^1].Level));
    }

    [Fact]
    public void Approval_RunStopsOrEnds_IsGone()
    {
        var question = new ApprovalRequested("agent", "q1", "add_note", new Dictionary<string, string>());
        _monitor.Apply(question);
        _monitor.Stop(null);
        Assert.Null(_monitor.Approval);
        Assert.Equal(StepStatus.Cancelled, _monitor.StepOf("agent")!.Status);

        _monitor.Start(null);
        _monitor.Apply(question);
        _monitor.Apply(new RunCompleted(RunStatus.Cancelled, [], 1));
        Assert.Null(_monitor.Approval);
    }

    [Fact]
    public void Apply_ToolCalls_AreLinesWithInputsResultAndTime()
    {
        var started = new ToolCallEntry("1", "find_order", ToolCallState.Started) { Inputs = new Dictionary<string, string> { ["number"] = "7", ["note"] = new string('x', 200) } };
        _monitor.Apply(new ToolCallReported("agent", started));
        _monitor.Apply(new ToolCallReported("agent", started with { State = ToolCallState.Succeeded, Result = "late\nby a day", ElapsedMilliseconds = 12 }));
        _monitor.Apply(new ToolCallReported("agent", new ToolCallEntry("2", "delete_orders", ToolCallState.Started)));
        _monitor.Apply(new ToolCallReported("agent", new ToolCallEntry("2", "delete_orders", ToolCallState.Refused) { Result = "There is no \"delete_orders\" here." }));
        _monitor.Apply(new ToolCallReported("agent", new ToolCallEntry("3", "find_order", ToolCallState.Failed) { ElapsedMilliseconds = 3 }));
        _monitor.Apply(new WidgetSucceeded("agent", [], 40));

        var lines = _monitor.Console.Where(line => line.Kind is LineKind.Call or LineKind.CallResult).ToList();
        Assert.StartsWith("AGENT · find_order(number: 7, note: xxx", lines[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("…)", lines[0].Text, StringComparison.Ordinal);
        Assert.Equal(200, lines[0].Details!["note"].Length);
        Assert.Equal("AGENT · find_order answered in 12 ms: late by a day", lines[1].Text);
        Assert.Equal("late\nby a day", lines[1].Details!["result"]);
        Assert.Equal("AGENT · delete_orders()", lines[2].Text);
        Assert.Equal(("AGENT · delete_orders was not called: There is no \"delete_orders\" here.", RunLevel.Warning), (lines[3].Text, lines[3].Level));
        Assert.Equal("AGENT · find_order failed in 3 ms", lines[4].Text);
        Assert.Equal(2, _monitor.StepOf("agent")!.ToolCalls);
        Assert.All(lines, line => Assert.NotEqual(MudBlazor.Icons.Material.Filled.Terminal, TerminalLine.IconOf(line.Kind)));
    }
}

/// <summary>The editor of a list of tools (R7.6).</summary>
public sealed class ToolsPropertyEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([TestWidgets.Agent]);
    private readonly EditorSession _session;
    private readonly EditorNode _node;

    public ToolsPropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _node = _model.AddNode(TestWidgets.Agent.TypeId, 0, 0);
        Render<MudBlazor.MudPopoverProvider>();
    }

    [Fact]
    public async Task AddAndRemove_Tools_StoresTheirNamesInOrder()
    {
        _session.SetTools([Tool("find_order", onlyReads: true), Tool("add_note", network: true)]);
        var cut = RenderField();
        Assert.False(_node.Properties.ContainsKey("tools"));

        await cut.InvokeAsync(() => cut.FindComponent<MudBlazor.MudSelect<string>>().Instance.ValueChanged.InvokeAsync("find_order"));
        await cut.InvokeAsync(() => cut.FindComponent<MudBlazor.MudSelect<string>>().Instance.ValueChanged.InvokeAsync("add_note"));

        Assert.Equal("""["find_order","add_note"]""", _node.Properties["tools"]!.ToJsonString());
        cut.Render();
        Assert.Equal(["find_orderOnly reads", "add_noteChanges something · may use the network"], cut.FindAll(".tool-text").Select(each => each.TextContent));

        cut.On("[aria-label='Remove find_order from Tools']", each => each.Click());
        Assert.Equal("""["add_note"]""", _node.Properties["tools"]!.ToJsonString());
        cut.On("[aria-label='Remove add_note from Tools']", each => each.Click());
        Assert.False(_node.Properties.TryGetPropertyValue("tools", out var left) && left is not null);
    }

    [Fact]
    public void Render_ImportedNames_StayListedSoTheyCanBeRemoved()
    {
        _model.SetProperty(_node.Id, "tools", new JsonArray("gone", 5, "GONE"));

        var cut = RenderField();

        Assert.Equal("goneNot on the Tools page", Assert.Single(cut.FindAll(".tool-text")).TextContent);
        Assert.Contains("No tools yet", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_TheMostTools_OffersNoMore()
    {
        var names = Enumerable.Range(1, ToolRef.MaxPerWidget).Select(number => $"tool_{number}").ToList();
        _session.SetTools([.. names.Select(name => Tool(name)), Tool("one_more", onlyReads: true, network: true)]);
        _model.SetProperty(_node.Id, "tools", new JsonArray([.. names.Select(name => (JsonNode)name)]));

        var cut = RenderField();

        Assert.Contains("At most 20 tools.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Model_ListOfTools_RoundTripsAndDescribesItself()
    {
        _model.SetProperty(_node.Id, "tools", new JsonArray("find_order", "add_note"));

        var saved = NeuRail.Core.Serialization.WorkflowSerializer.Write(_model.ToDocument());
        var opened = new EditorModel([TestWidgets.Agent]);
        opened.Load(NeuRail.Core.Serialization.WorkflowSerializer.Read(saved).Workflow!);

        var property = TestWidgets.Agent.Properties.Single(each => each.Id == "tools");
        Assert.Equal("""["find_order","add_note"]""", opened.Nodes.Single().Properties["tools"]!.ToJsonString());
        Assert.Equal("find_order, add_note", EditorModel.Describe(opened.Nodes.Single(), property));
    }

    private IRenderedComponent<PropertyField> RenderField() => Render<PropertyField>(parameters => parameters
        .Add(field => field.Node, _node)
        .Add(field => field.Property, _node.Descriptor!.Properties.Single(each => each.Id == "tools"))
        .AddCascadingValue(_session));

    private static ToolDto Tool(string name, bool onlyReads = false, bool network = false) => new(
        Guid.NewGuid(), name, null, ToolLanguage.Python, "print(1)", [], [], new Dictionary<string, string>(), 30, network, "HASH", DateTime.UnixEpoch, DateTime.UnixEpoch)
    { OnlyReads = onlyReads };
}
