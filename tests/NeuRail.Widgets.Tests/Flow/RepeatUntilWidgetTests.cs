using NeuRail.Core.Artifacts;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Flow;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Flow;

/// <summary>
/// Repeat Until (R3.2): an expression or a judge decides after each round, early stops, the budget, the best round, one
/// round in a draft, frozen verdicts and corrections, and the Rounds table. The engine's side is in the engine tests.
/// </summary>
public sealed class RepeatUntilWidgetTests
{
    private static readonly AssistantSettings JudgeSettings = new() { Credential = new CredentialRef("Local Ollama"), Model = "llama3.2" };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_ExpressionTrueOnRoundTwo_StopsThere()
    {
        var harness = Harness(w => w.Condition = "round >= 2 && len(result) > len(previous)");

        Assert.Equal(["draft"], harness.Widget.GetItems(harness.Context));
        var first = await AfterAsync(harness, 0, "draft one");
        var second = await AfterAsync(harness, 1, "draft one, longer");
        await harness.RunAsync(Token);

        Assert.Equal((false, "draft one"), (first.Stop, first.NextItem));
        Assert.True(second.Stop);
        Assert.Equal("draft one, longer", harness.Output(w => w.Final));
        var rounds = harness.Output(w => w.Rounds)!;
        Assert.Equal(2, rounds.Rows.Count);
        Assert.Equal([1m, false, "The condition is false."], rounds.Rows[0].Take(3));
        Assert.Equal(true, rounds.Rows[1][1]);
        Assert.Contains(harness.Traces, entry => entry.Message == "↺ Round 2 of 3: The condition is false.");
        Assert.Contains(harness.Traces, entry => entry.Message.StartsWith("✓ Round 2 of 3 met the condition", StringComparison.Ordinal));
        Assert.Empty(harness.Context.Reported);
    }

    [Fact]
    public async Task Rounds_ResultUnchanged_StopsEarly()
    {
        var harness = Harness(w => w.Condition = "false");
        harness.Widget.GetItems(harness.Context);

        await AfterAsync(harness, 0, "same");
        var second = await AfterAsync(harness, 1, "same");

        Assert.True(second.Stop);
        Assert.Contains(harness.Traces, entry => entry.Message == "■ Stopped after round 2 of 3: nothing changed since round 1.");
    }

    [Fact]
    public async Task Rounds_UsedUp_WarnsAndReturnsTheBestByScore()
    {
        var harness = Harness(w =>
        {
            w.Condition = "false";
            w.MaxRounds = 3;
            w.Return = RepeatReturn.Best;
            w.BestBy = "0 - len(result)";
        });
        harness.Widget.GetItems(harness.Context);

        await AfterAsync(harness, 0, "medium");
        await AfterAsync(harness, 1, "s");
        var last = await AfterAsync(harness, 2, "the longest one");
        await harness.RunAsync(Token);

        Assert.False(last.Stop); // the engine stops after the last round whatever the widget says
        Assert.Equal("s", harness.Output(w => w.Final));
        var issue = Assert.Single(harness.Context.Reported);
        Assert.Equal(IssueCodes.RoundsUsedUp, issue.Code);
        Assert.Contains("3 rounds were used up", issue.Message, StringComparison.Ordinal);
        Assert.Equal(-1m, harness.Output(w => w.Rounds)!.Rows[1][3]);
    }

    [Fact]
    public async Task Rounds_TokenBudgetSpent_Stops()
    {
        var harness = Harness(w =>
        {
            w.Condition = "false";
            w.TokenBudget = 100;
        });
        harness.Widget.GetItems(harness.Context);

        var decision = await harness.Widget.AfterRoundAsync(
            harness.Context, [new FrameItemResult(0, "draft", RunStatus.Succeeded, "a") { Usage = new ModelUsage(80, 40) }], Token);
        await harness.RunAsync(Token);

        Assert.True(decision.Stop);
        Assert.Contains(harness.Traces, entry => entry.Kind == TraceKind.Warning && entry.Message.Contains("token budget of 100", StringComparison.Ordinal));
        Assert.Contains("token budget was spent", Assert.Single(harness.Context.Reported).Message, StringComparison.Ordinal);
        Assert.Equal(120m, harness.Output(w => w.Rounds)!.Rows[0][4]);
    }

    [Theory]
    [InlineData(RunMode.Draft)]
    [InlineData(RunMode.PlanPreview)]
    public async Task Draft_RunsOneRound_AndSaysSo(RunMode mode)
    {
        var harness = Harness(w => w.Condition = "false");
        harness.Context.Run = harness.Context.Run with { Mode = mode };

        harness.Widget.GetItems(harness.Context);
        await AfterAsync(harness, 0, "first");
        await harness.RunAsync(Token);

        Assert.Equal(1, ((IRepeatFrameWidget)harness.Widget).MaxRounds);
        Assert.Contains("A draft runs one round", Assert.Single(harness.Context.Reported).Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Final_UsesMaxRounds()
    {
        var harness = Harness(w => w.MaxRounds = 7);

        harness.Widget.GetItems(harness.Context);

        Assert.Equal(7, ((IRepeatFrameWidget)harness.Widget).MaxRounds);
    }

    [Fact]
    public async Task Execute_KeepsEachRoundsResultAsAnArtifact()
    {
        var store = new MemoryArtifactStore();
        var harness = Harness(w => w.Condition = "round >= 2");
        harness.Context.Artifacts = store;
        harness.Widget.GetItems(harness.Context);

        await AfterAsync(harness, 0, "one");
        await AfterAsync(harness, 1, "two");
        await harness.RunAsync(Token);

        var rounds = store.Puts.Where(put => put.Folder == ArtifactFolder.Renders).ToList();
        Assert.Equal(["round-1", "round-2"], rounds.Select(put => put.Qualifier));
        Assert.All(rounds, put => Assert.Equal((RepeatUntilWidget.Subject, "result"), (put.Subject, put.Kind)));
    }

    [Fact]
    public async Task Judge_Yes_StopsAndKeepsTheVerdictAndTheDecision()
    {
        var store = new MemoryArtifactStore();
        var harness = Judged(store);
        harness.ChatClients.ReplyWith("NO - the second claim has no source", "Yes: every claim cites a contract.");
        harness.Widget.GetItems(harness.Context);

        var first = await AfterAsync(harness, 0, "Acme renews.");
        var second = await AfterAsync(harness, 1, "Acme renews [1].");
        await harness.RunAsync(Token);

        Assert.Equal((false, true), (first.Stop, second.Stop));
        var prompt = harness.ChatClients.Sent[0][1].Text;
        Assert.Contains("Condition: every claim cites a contract", prompt, StringComparison.Ordinal);
        Assert.Contains("<text>\nAcme renews.\n</text>", prompt, StringComparison.Ordinal);
        Assert.Equal(2, store.Puts.Count(put => put.Kind == RepeatJudge.Kind));
        var decisions = store.Puts.Single(put => put.Kind == Inferences.Kind);
        Assert.Equal((ArtifactFolder.Inferences, RepeatUntilWidget.Subject), (decisions.Folder, decisions.Subject));
        Assert.Equal("every claim cites a contract", harness.Output(w => w.Rounds)!.Rows[1][2]);
    }

    [Fact]
    public async Task Judge_FrozenVerdict_IsReadInsteadOfAskingAgain()
    {
        var store = new MemoryArtifactStore();
        var first = Judged(store);
        first.ChatClients.ReplyWith("yes - fine");
        first.Widget.GetItems(first.Context);
        await AfterAsync(first, 0, "Acme renews [1].");
        await first.RunAsync(Token);

        var second = Judged(store);
        second.Widget.GetItems(second.Context);
        var decision = await AfterAsync(second, 0, "Acme renews [1].");

        Assert.True(decision.Stop);
        Assert.Empty(second.ChatClients.Sent);
    }

    [Theory]
    [InlineData(OverrideAction.Edit, "yes", true, false)]
    [InlineData(OverrideAction.Choose, "no", false, false)]
    [InlineData(OverrideAction.Reject, null, true, true)]
    public async Task Judge_Correction_TakesOver(OverrideAction action, string? value, bool stops, bool rejected)
    {
        const string Result = "Acme renews.";
        var anchor = ArtifactHash.OfText("every claim cites a contract\n" + Result);
        var correction = new Override("round-1", RepeatJudge.Kind, action, anchor) { Value = value };
        var harness = Judged(new MemoryArtifactStore(), [correction]);
        harness.ChatClients.ReplyWith(action == OverrideAction.Choose ? "yes - looks fine" : "no - missing sources");
        harness.Widget.GetItems(harness.Context);

        var decision = await AfterAsync(harness, 0, Result);

        Assert.Equal(stops, decision.Stop);
        if (rejected)
        {
            var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));
            Assert.Contains("You rejected the judge's verdict on round 1", failure.Message, StringComparison.Ordinal);
            Assert.Equal(IssueCodes.RejectedGuess, Assert.Single(harness.Context.Reported).Code);
        }
        else
        {
            await harness.RunAsync(Token);
            Assert.Equal("Your correction.", harness.Output(w => w.Rounds)!.Rows[0][2]);
            Assert.Contains(harness.Traces, entry => entry.Message == "1 correction of yours applied");
        }
    }

    [Fact]
    public async Task Judge_CorrectionOfAnOlderResult_IsReportedStale()
    {
        var correction = new Override("round-1", RepeatJudge.Kind, OverrideAction.Edit, ArtifactHash.OfText("something else")) { Value = "yes" };
        var harness = Judged(new MemoryArtifactStore(), [correction]);
        harness.ChatClients.ReplyWith("yes - fine");
        harness.Widget.GetItems(harness.Context);

        await AfterAsync(harness, 0, "Acme renews [1].");
        await harness.RunAsync(Token);

        Assert.Equal(IssueCodes.StaleCorrection, Assert.Single(harness.Context.Reported).Code);
    }

    [Theory]
    [InlineData("yes", "yes", "The judge says yes.")]
    [InlineData("**No** — two claims lack sources.", "no", "two claims lack sources")]
    [InlineData("Maybe", null, "Maybe")]
    [InlineData("", null, "No reason given.")]
    public void Read_Reply_TakesTheFirstWordAndTheReason(string reply, string? answer, string reason) =>
        Assert.Equal((answer, reason), RepeatJudge.Read(reply));

    [Fact]
    public void Validate_EachMissingOrWrongField_IsAnError()
    {
        static IReadOnlyList<string?> Paths(Action<RepeatUntilWidget> configure)
        {
            var widget = new RepeatUntilWidget();
            configure(widget);
            return [.. WidgetValidator.Validate(widget).Select(issue => issue.Path)];
        }

        Assert.Equal(["condition"], Paths(_ => { }));
        Assert.Equal(["words", "judge"], Paths(w => w.StopWhen = StopCondition.Words));
        Assert.Equal(["maxRounds"], Paths(w => (w.Condition, w.MaxRounds) = ("true", 11)));
        Assert.Equal(["bestBy"], Paths(w => (w.Condition, w.Return) = ("true", RepeatReturn.Best)));
        Assert.Equal(["condition"], Paths(w => w.Condition = "len(result"));
        Assert.Equal(["words"], Paths(w => (w.Condition, w.Words) = ("true", new string('x', RepeatJudge.MaxWordsLength + 1))));
        Assert.Empty(Paths(w => w.Condition = "round >= 2"));
    }

    [Fact]
    public async Task Rounds_ConditionNotTrueOrFalse_Fails()
    {
        var harness = Harness(w => w.Condition = "len(result)");
        harness.Widget.GetItems(harness.Context);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => AfterAsync(harness, 0, "x"));

        Assert.Contains("didn't give true or false", failure.Message, StringComparison.Ordinal);
        Assert.Equal("condition", failure.Property);
    }

    [Theory]
    [InlineData("1 / (len(result) - 1)", "len(result)", "condition")]
    [InlineData("false", "result", "bestBy")]
    [InlineData("false", "1 / (len(result) - 1)", "bestBy")]
    public async Task Rounds_ExpressionThatFailsInARun_NamesItsProperty(string condition, string bestBy, string expected)
    {
        // R7.12, DEC-157: the failure names the field the expression is written in.
        var harness = Harness(w => (w.Condition, w.Return, w.BestBy) = (condition, RepeatReturn.Best, bestBy));
        harness.Widget.GetItems(harness.Context);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => AfterAsync(harness, 0, "x"));

        Assert.Equal(expected, failure.Property);
    }

    [Fact]
    public void RoundTrips() =>
        WidgetAssert.RoundTrips<RepeatUntilWidget>(w =>
        {
            w.StopWhen = StopCondition.Words;
            w.Words = "every claim cites a contract";
            w.Judge = new AgentRef("Critic");
            w.MaxRounds = 5;
            w.TokenBudget = 4000;
            w.Return = RepeatReturn.Best;
            w.BestBy = "len(result)";
            w.Overrides = [new Override("round-2", RepeatJudge.Kind, OverrideAction.Edit, ArtifactHash.OfText("x")) { Value = "yes" }];
        });

    [Fact]
    public void Descriptor_IsAFrameWithADraftProfile()
    {
        var descriptor = Core.Descriptors.WidgetDescriptor.Create(typeof(RepeatUntilWidget));

        Assert.Equal(("one round", "item", "result"), (descriptor.DraftProfile, descriptor.Frame?.ItemOutput, descriptor.Frame?.ResultInput));
    }

    private static WidgetTestHarness<RepeatUntilWidget> Harness(Action<RepeatUntilWidget> configure) =>
        new WidgetTestHarness<RepeatUntilWidget>(configure).WithInput(w => w.Input, "draft");

    private static WidgetTestHarness<RepeatUntilWidget> Judged(MemoryArtifactStore store, IReadOnlyList<Override>? corrections = null)
    {
        var harness = new WidgetTestHarness<RepeatUntilWidget>(
            w =>
            {
                w.StopWhen = StopCondition.Words;
                w.Words = "every claim cites a contract";
                w.Judge = new AgentRef("Critic");
                w.Overrides = corrections ?? [];
            },
            services => services.AddSingleton<IAssistantProvider>(new FakeAssistants())).WithAgent(new AgentDefinition { Name = "critic", Assistant = "Judge" }).WithInput(w => w.Input, "draft");
        harness.Context.Artifacts = store;
        return harness;
    }

    // One round more: the rounds so far are rebuilt from the widget's Rounds-to-be, as the engine passes them all.
    private static Task<RoundDecision> AfterAsync(WidgetTestHarness<RepeatUntilWidget> harness, int index, string result) =>
        harness.Widget.AfterRoundAsync(harness.Context, [new FrameItemResult(index, "item", RunStatus.Succeeded, result)], Token);

    private sealed class FakeAssistants : IAssistantProvider
    {
        public Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken) => Task.FromResult(JudgeSettings);
    }
}
