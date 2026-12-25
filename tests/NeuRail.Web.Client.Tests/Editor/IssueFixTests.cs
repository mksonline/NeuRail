using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// One-click fixes (R7.16, DEC-148): the field, the card and the terminal offer them, nothing changes without a click, and
/// each is one step in Undo. No server is there: what shows comes from the descriptor's rules alone (R7.15).
/// </summary>
public sealed class IssueFixTests : ClientTestContext
{
    private const string Both = "Choose an assistant, or a connection and a model, not both.";

    private static readonly WidgetDescriptor Chat = TestWidgets.LlmChat with
    {
        Properties =
        [
            new PropertyDescriptor { Id = "assistant", Label = "Assistant", ValueType = "assistant", Editor = Editors.Text, Required = false, Group = PropertyGroup.Basic },
            .. TestWidgets.LlmChat.Properties.Select(property => property.Id is "credential" or "model" ? property with { Required = false, Editor = Editors.Text } : property),
        ],
        OneOf = [new PropertyChoice("assistant", ["credential", "model"], Both, "Clear one.")],
    };

    private readonly EditorModel _model = new([Chat, TestWidgets.TextInput]);
    private readonly EditorSession _session;

    public IssueFixTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        Load();
    }

    private EditorNode Llm => _model.Find("llm")!;

    [Fact]
    public void BothWaysSet_BothFieldsSayItAndOfferToClearThemselves()
    {
        var cut = RenderCard();

        Assert.Equal(["Clear the assistant"], Labels(cut, "[data-field=assistant] .fix"));
        Assert.Equal(["Clear the connection"], Labels(cut, "[data-field=credential] .fix"));
        Assert.Empty(cut.FindAll("[data-field=model] .fix"));
        Assert.Equal(2, _session.IssuesOf(Llm).Count(issue => issue.Message == Both));
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void Click_ClearsTheOneProperty_AndUndoBringsItBack()
    {
        var before = Llm.Properties.DeepClone();
        var changes = _model.Changes;
        var cut = RenderCard();

        cut.Find("[data-fix=credential]").Click();

        cut.WaitForAssertion(() => Assert.False(Llm.IsSet("credential")));
        Assert.Equal((changes + 1, "Undo: Clear the connection"), (_model.Changes, _model.UndoLabel));
        Assert.DoesNotContain(_session.IssuesOf(Llm), issue => issue.Message == Both);
        cut.Render();
        Assert.Empty(cut.FindAll(".field .fix"));

        Assert.True(_model.Undo());
        Assert.True(JsonNode.DeepEquals(before, Llm.Properties));
        Assert.False(_model.CanUndo);
        Assert.False(_model.Undo());
    }

    [Fact]
    public void Undo_TheValueWasTypedSince_LeavesTheTypingAlone()
    {
        _model.Apply(Fix("credential"));
        _model.SetProperty("llm", "credential", "Typed");

        Assert.False(_model.CanUndo);
        Assert.False(_model.Undo());
        Assert.Equal("Typed", Llm.Properties["credential"]!.GetValue<string>());
    }

    [Fact]
    public void Undo_TheValueWasTypedAndClearedByHand_StaysCleared()
    {
        _model.Apply(Fix("credential"));
        _model.SetProperty("llm", "credential", "Typed");
        _model.SetProperty("llm", "credential", null);

        Assert.False(_model.Undo());
        Assert.False(Llm.IsSet("credential"));
    }

    [Fact]
    public void Undo_ANewWidgetGotTheRemovedOnesId_LeavesItAlone()
    {
        _model.RemoveNode("llm");
        var first = _model.AddNode(Chat.TypeId, 0, 0);
        _model.SetProperty(first.Id, "credential", "Local");
        Assert.True(_model.Apply(new IssueFix("Clear it", first.Id, "credential")));

        _model.RemoveNode(first.Id);
        var second = _model.AddNode(Chat.TypeId, 0, 0);

        Assert.Equal(first.Id, second.Id);
        Assert.False(_model.Undo());
        Assert.False(second.IsSet("credential"));
    }

    [Fact]
    public void Undo_AfterTheWidgetWasRemovedOrAnotherWorkflowLoaded_HasNothing()
    {
        _model.Apply(Fix("credential"));
        _model.RemoveNode("llm");
        Assert.False(_model.CanUndo);

        Load();
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void Undo_SeveralFixes_TakesThemBackLastFirstAndKeepsTheLatest()
    {
        for (var i = 0; i <= EditorModel.MaxUndo; i++)
        {
            Assert.True(_model.Apply(new IssueFix("Set", "llm", "maxOutputTokens", i + 1)));
        }

        Assert.True(_model.Undo());
        Assert.Equal(EditorModel.MaxUndo, Llm.Properties["maxOutputTokens"]!.GetValue<int>());
        for (var i = 1; i < EditorModel.MaxUndo; i++)
        {
            Assert.True(_model.Undo());
        }

        // The first step fell off the list.
        Assert.False(_model.Undo());
        Assert.Equal(1, Llm.Properties["maxOutputTokens"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("gone", "credential", null)]
    [InlineData("llm", "gone", null)]
    [InlineData("llm", "model", null)]
    [InlineData("llm", "credential", 5.0)]
    [InlineData("llm", "temperature", double.NaN)]
    [InlineData("llm", "temperature", 9.0)]
    public void Apply_NothingToDoOrNotANumber_ChangesNothing(string widget, string property, double? value)
    {
        var changes = _model.Changes;

        Assert.False(_model.Apply(new IssueFix("Do it", widget, property, value)));

        Assert.Equal((changes, false), (_model.Changes, _model.CanUndo));
    }

    [Fact]
    public void AnAdvancedSetting_TheCardOffersTheFixInDesignerAndTheFieldInExpert()
    {
        var cut = RenderCard();
        Assert.Equal(["Set the temperature to 2"], Labels(cut, ".card-fixes .fix"));

        cut.InvokeAsync(() => _session.Show(new IssueTarget { WidgetId = "llm", Property = "temperature" }));
        cut.Render();
        Assert.Empty(cut.FindAll(".card-fixes"));

        cut.Find("[data-field=temperature] .fix").Click();
        cut.WaitForAssertion(() => Assert.True(JsonNumbers.TryGetDouble(Llm.Properties["temperature"], out var number) && number.Equals(2)));
    }

    [Fact]
    public void Terminal_OffersTheFixOfAnOpenProblem()
    {
        var lines = LiveTerminal.ProblemLines(_session.OpenIssues(), id => id);
        var line = lines.Single(each => each.Fix?.Property == "credential");
        var cut = Render<TerminalLine>(p => p.Add(each => each.Entry, line).AddCascadingValue(_session));

        cut.Find(".fix").Click();

        cut.WaitForAssertion(() => Assert.False(Llm.IsSet("credential")));
    }

    [Fact]
    public void Offers_AFixOnlyTheServerFound_WhileItsCheckIsOfThisWorkflow()
    {
        var fix = new IssueFix("Clear the model", "llm", "model");
        _model.SetProperty("llm", "model", "m");
        Assert.False(_session.Offers(fix));

        _session.SetCheck(new CheckResultDto([ValidationIssue.Info("FCH9999", "Odd.").On("llm", "model") with { Fix = fix }], new CostEstimateDto(0, 0, null, null, null), []));
        Assert.True(_session.Offers(fix));

        _model.SetProperty("llm", "systemPrompt", "Changed since");
        Assert.False(_session.Offers(fix));
    }

    private IRenderedComponent<NodeCard> RenderCard() => Render<NodeCard>(p => p.Add(card => card.Node, Llm).AddCascadingValue(_session));

    private static IssueFix Fix(string property) => new("Clear it", "llm", property);

    private static IEnumerable<string> Labels(IRenderedComponent<NodeCard> cut, string selector) => cut.FindAll(selector).Select(button => button.TextContent.Trim());

    private void Load() => _model.Load(new WorkflowDocument
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            new WidgetNode { Id = "in", Type = TestWidgets.TextInput.TypeId, Version = 1, Position = new(0, 0) },
            new WidgetNode
            {
                Id = "llm",
                Type = Chat.TypeId,
                Version = 1,
                Position = new(0, 0),
                Properties = new JsonObject { ["assistant"] = "Reviewer", ["credential"] = "Local", ["temperature"] = 9 },
            },
        ],
        Links = [new Link("in.text", "llm.prompt")],
    });
}
