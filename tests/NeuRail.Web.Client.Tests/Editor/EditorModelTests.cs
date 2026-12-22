using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The workflow held in the browser: changes, the link rules and named inputs (R1.25, R1.28, R1.48).</summary>
public sealed class EditorModelTests
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private int _changed;

    public EditorModelTests() => _model.Changed += () => _changed++;

    private static PortAddress At(string address) => PortAddress.TryParse(address, out var port) ? port : throw new ArgumentException(address);

    [Fact]
    public void Load_ThenToDocument_GivesTheSameWorkflow()
    {
        var workflow = HelloWorld();

        _model.Load(workflow);

        Assert.Equal(WorkflowSerializer.Write(workflow), WorkflowSerializer.Write(_model.ToDocument()));
        Assert.False(_model.IsDirty);
        Assert.Equal(1, _changed);
    }

    [Fact]
    public void Load_WidgetWithBreakpoints_KeepsThemOnSave()
    {
        // DEC-070/DEC-081: breakpoints set in the file, checkpoints included, survive an edit in the editor.
        var workflow = HelloWorld() with
        {
            Widgets = [.. HelloWorld().Widgets.Select(widget => widget.Id == "llm" ? widget with { Breakpoints = ["before", "before-query"] } : widget)],
        };

        _model.Load(workflow);

        Assert.Equal(WorkflowSerializer.Write(workflow), WorkflowSerializer.Write(_model.ToDocument()));
        Assert.True(_model.HasBreakpoints);
    }

    [Fact]
    public void SetBreakpointBefore_OnAndOff_KeepsCheckpointsAndMarksTheWorkflowChanged()
    {
        var workflow = HelloWorld() with
        {
            Widgets = [.. HelloWorld().Widgets.Select(widget => widget.Id == "llm" ? widget with { Breakpoints = ["before-query"] } : widget)],
        };
        _model.Load(workflow);

        _model.SetBreakpointBefore("llm", on: true);
        var on = _model.ToDocument().Widgets.Single(widget => widget.Id == "llm").Breakpoints;
        _model.SetBreakpointBefore("llm", on: false);

        Assert.Equal(["before", "before-query"], on);
        Assert.Equal(["before-query"], _model.ToDocument().Widgets.Single(widget => widget.Id == "llm").Breakpoints);
        Assert.True(_model.IsDirty);
        Assert.False(_model.Find("llm")!.BreaksBefore);
    }

    [Fact]
    public void Load_ThenToDocument_GivesTheSameWorkflow_WithoutBreakpoints_HasNone()
    {
        _model.Load(HelloWorld());

        Assert.False(_model.HasBreakpoints);
        Assert.All(_model.ToDocument().Widgets, widget => Assert.Null(widget.Breakpoints));
    }

    [Fact]
    public void Load_LinksInAnotherOrderThanTheNames_FollowTheNames()
    {
        var workflow = HelloWorld() with
        {
            Links =
            [
                new Link("tone.text", "template.input") { Name = "tone" },
                new Link("greeting.text", "template.input") { Name = "greeting" },
                new Link("template.prompt", "llm.prompt"),
            ],
        };

        _model.Load(workflow);

        Assert.Equal(["greeting", "tone", null], _model.Links.Select(link => link.Name));
    }

    [Fact]
    public void Load_UnknownTypeAndBadLink_KeepsTheWidgetAndSkipsTheLink()
    {
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "old", Type = "acme.gone", Version = 3, Position = new Position(0, 0) }],
            Links = [new Link("nowhere", "old.in")],
        });

        var node = Assert.Single(_model.Nodes);
        Assert.Null(node.Descriptor);
        Assert.Equal("acme.gone", node.DisplayName);
        Assert.Empty(_model.Links);
        Assert.Contains("doesn't offer the widget type acme.gone", Assert.Single(_model.IssuesOf(node)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddNode_SameTypeTwice_GetsNumberedIdsSnappedToTheGrid()
    {
        var first = _model.AddNode("flowchemy.text-input", 100, 37);
        var second = _model.AddNode("flowchemy.text-input", 0, 0);

        Assert.Equal(("text-input", "text-input-2"), (first.Id, second.Id));
        Assert.Equal((96d, 48d), (first.X, first.Y));
        Assert.True(_model.IsDirty);
        Assert.Equal(2, _changed);
        Assert.Equal(2, _model.Changes);
    }

    [Fact]
    public void AddNode_UnknownType_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => _model.AddNode("acme.gone", 0, 0));
    }

    [Fact]
    public void AddNode_WorkflowFull_Throws()
    {
        for (var i = 0; i < EditorModel.MaxWidgets; i++)
        {
            _model.AddNode("flowchemy.text-output", 0, 0);
        }

        var exception = Assert.Throws<InvalidOperationException>(() => _model.AddNode("flowchemy.text-output", 0, 0));

        Assert.Contains("500", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MoveNode_SnapsAndIgnoresNoMove()
    {
        var node = _model.AddNode("flowchemy.text-input", 0, 0);
        var revision = node.Revision;

        _model.MoveNode(node.Id, 50, 70);
        _model.MoveNode(node.Id, 47, 73);
        _model.MoveNode("missing", 1, 1);

        Assert.Equal((48d, 72d), (node.X, node.Y));
        Assert.Equal(revision + 1, node.Revision);
    }

    [Fact]
    public void RemoveNode_RemovesItsLinks()
    {
        _model.Load(HelloWorld());

        _model.RemoveNode("template");
        _model.RemoveNode("missing");

        Assert.DoesNotContain(_model.Nodes, node => node.Id == "template");
        Assert.Empty(_model.Links);
        Assert.True(_model.IsDirty);
    }

    [Fact]
    public void SetLabel_TrimsAndBlankClears()
    {
        var node = _model.AddNode("flowchemy.text-input", 0, 0);

        _model.SetLabel(node.Id, "  Audience ");
        Assert.Equal(("Audience", "Audience"), (node.Label, node.DisplayName));
        var revision = node.Revision;
        _model.SetLabel(node.Id, "Audience");
        Assert.Equal(revision, node.Revision);

        _model.SetLabel(node.Id, "  ");
        _model.SetLabel("missing", "x");
        Assert.Equal((null, "Text Input"), (node.Label, node.DisplayName));
    }

    [Fact]
    public void SetProperty_SetsReplacesAndClearsToTheDefault()
    {
        var node = _model.AddNode("flowchemy.llm-chat", 0, 0);
        var temperature = TestWidgets.LlmChat.Properties.Single(property => property.Id == "temperature");
        Assert.Equal(0.7, node.ValueOf(temperature)!.GetValue<double>());

        _model.SetProperty(node.Id, "temperature", JsonValue.Create(1.2));
        var revision = node.Revision;
        _model.SetProperty(node.Id, "temperature", JsonValue.Create(1.2));
        Assert.Equal(revision, node.Revision);
        Assert.True(node.IsSet("temperature"));

        _model.SetProperty(node.Id, "temperature", null);
        _model.SetProperty(node.Id, "temperature", null);
        _model.SetProperty("missing", "temperature", JsonValue.Create(1));
        Assert.False(node.IsSet("temperature"));
        Assert.Equal(revision + 1, node.Revision);
    }

    [Fact]
    public void SetProperty_ValueOfAnotherTree_IsCopied()
    {
        var node = _model.AddNode("flowchemy.prompt-template", 0, 0);
        var other = new JsonObject { ["table"] = new JsonObject { ["name"] = "x" } };

        _model.SetProperty(node.Id, "variables", other["table"]);

        Assert.Equal("x", node.Properties["variables"]!["name"]!.GetValue<string>());
        Assert.NotNull(other["table"]);
    }

    [Theory]
    [InlineData("out.text", "in.text", null, "Link an output")]
    [InlineData("in.missing", "out.text", null, "Link an output")]
    [InlineData("in.text", "gone.text", null, "isn't on the canvas")]
    [InlineData("in.text", "sink.documents", null, "gives text, but Document Sink's Documents takes documents")]
    [InlineData("in.text", "template.input", "mood", "has no input named mood")]
    [InlineData("in.text", "out.text", "mood", "has no input named mood")]
    public void CheckLink_Refused_SaysWhy(string from, string to, string? name, string reason)
    {
        _model.Load(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("in", TestWidgets.TextInput), Node("out", TestWidgets.TextOutput), Node("sink", TestWidgets.DocumentSink), Node("template", TestWidgets.PromptTemplate)] });

        var problem = _model.CheckLink(At(from), At(to), name);

        Assert.Contains(reason, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("text", "text", true)]
    [InlineData("documents", "text", true)]
    [InlineData("text", "documents", false)]
    public void CanLink_DataTypes_FollowsTheModelsRegistry(string from, string to, bool expected) =>
        Assert.Equal(expected, _model.CanLink(from, to));

    [Fact]
    public void MaxWidgets_IsTheLimitTheServerReads() =>
        Assert.Equal(ProjectReadOptions.DefaultMaxWidgetsPerWorkflow, EditorModel.MaxWidgets);

    [Fact]
    public void CheckLink_DocumentsIntoText_IsAllowedThroughTheConverter()
    {
        _model.Load(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("loader", TestWidgets.DocumentLoader), Node("template", TestWidgets.PromptTemplate)] });

        Assert.Null(_model.Connect(At("loader.documents"), At("template.input")));
        Assert.Single(_model.Links);
    }

    [Fact]
    public void CheckLink_IntoItself_IsRefused()
    {
        _model.Load(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("template", TestWidgets.PromptTemplate)] });

        Assert.Contains("can't feed itself", _model.CheckLink(At("template.prompt"), At("template.input")), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_ThatWouldMakeALoop_IsRefused()
    {
        _model.Load(HelloWorld());

        var problem = _model.Connect(At("llm.response"), At("template.input"));

        Assert.Contains("loop", problem, StringComparison.Ordinal);
        Assert.Equal(3, _model.Links.Count);
    }

    [Fact]
    public void Connect_SameLinkTwice_IsRefused()
    {
        _model.Load(HelloWorld());

        Assert.Contains("already linked", _model.Connect(At("template.prompt"), At("llm.prompt")), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_IntoASingleInput_ReplacesItsLink()
    {
        _model.Load(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("a", TestWidgets.TextInput), Node("b", TestWidgets.TextInput), Node("out", TestWidgets.TextOutput)] });
        _model.Connect(At("a.text"), At("out.text"));

        Assert.Null(_model.Connect(At("b.text"), At("out.text")));

        Assert.Equal("b", Assert.Single(_model.Links).From.WidgetId);
    }

    [Fact]
    public void Connect_IntoATakenNamedInput_IsRefused()
    {
        _model.Load(HelloWorld());
        _model.AddNode("flowchemy.text-input", 0, 0);

        var problem = _model.Connect(At("text-input.text"), At("template.input"), "greeting");

        Assert.Contains("already has a link", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_IntoAMultiInput_AddsAndKeepsCardOrder()
    {
        _model.Load(HelloWorld());
        _model.AddNode("flowchemy.text-input", 0, 0);

        Assert.Null(_model.Connect(At("text-input.text"), At("template.input")));

        Assert.Equal(["greeting", "tone", null], _model.LinksInto("template", "input").Select(link => link.Name));
        Assert.Equal(
            [new InputEntry("greeting", _model.Links[0]), new InputEntry("tone", _model.Links[1]), new InputEntry(null, _model.LinksInto("template", "input")[2])],
            _model.EntriesOf("template", "input"));
    }

    [Theory]
    [InlineData("Tone", "Start with a lowercase letter")]
    [InlineData("", "Start with a lowercase letter")]
    [InlineData("tone", "already an input")]
    public void AddNamedInput_BadName_SaysWhy(string name, string reason)
    {
        _model.Load(HelloWorld());

        Assert.Contains(reason, _model.AddNamedInput("template", "input", name), StringComparison.Ordinal);
    }

    [Fact]
    public void AddNamedInput_OnAnInputThatTakesOneLink_IsRefused()
    {
        _model.Load(HelloWorld());

        Assert.Contains("several links", _model.AddNamedInput("llm", "prompt", "extra"), StringComparison.Ordinal);
        Assert.Contains("several links", _model.AddNamedInput("missing", "input", "extra"), StringComparison.Ordinal);
    }

    [Fact]
    public void AddNamedInput_AddsAtTheEnd()
    {
        _model.Load(HelloWorld());

        Assert.Null(_model.AddNamedInput("template", "input", "audience"));

        Assert.Equal(["greeting", "tone", "audience"], _model.Find("template")!.NamesOf("input"));
        Assert.Equal(new InputEntry("audience", null), _model.EntriesOf("template", "input")[2]);
    }

    [Fact]
    public void RemoveNamedInput_RemovesItsLink()
    {
        _model.Load(HelloWorld());

        _model.RemoveNamedInput("template", "input", "greeting");
        _model.RemoveNamedInput("template", "input", "missing");

        Assert.Equal(["tone"], _model.Find("template")!.NamesOf("input"));
        Assert.DoesNotContain(_model.Links, link => link.Name == "greeting");
    }

    [Fact]
    public void RemoveNamedInput_LastOne_DropsTheInputSettings()
    {
        _model.Load(HelloWorld() with { Widgets = [.. HelloWorld().Widgets.Select(widget => widget.Id == "template" ? widget with { Inputs = new Dictionary<string, InputSettings> { ["input"] = new() { Names = ["greeting"] } } } : widget)], Links = [] });

        _model.RemoveNamedInput("template", "input", "greeting");

        Assert.Null(_model.ToDocument().Widgets.Single(widget => widget.Id == "template").Inputs);
    }

    [Fact]
    public void MoveEntry_ReordersNamesAndTheirLinks()
    {
        _model.Load(HelloWorld());

        _model.MoveEntry("template", "input", 1, 0);

        Assert.Equal(["tone", "greeting"], _model.Find("template")!.NamesOf("input"));
        Assert.Equal(["tone", "greeting", null], _model.Links.Select(link => link.Name));
        Assert.True(_model.IsDirty);
    }

    [Fact]
    public void MoveEntry_UnnamedLinks_SwapTheirOrder()
    {
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Node("a", TestWidgets.TextInput), Node("b", TestWidgets.TextInput), Node("template", TestWidgets.PromptTemplate)],
            Links = [new Link("a.text", "template.input"), new Link("b.text", "template.input")],
        });

        _model.MoveEntry("template", "input", 0, 1);

        Assert.Equal(["b", "a"], _model.Links.Select(link => link.From.WidgetId));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 5)]
    public void MoveEntry_OutOfRangeOrSamePlace_ChangesNothing(int from, int to)
    {
        _model.Load(HelloWorld());

        _model.MoveEntry("template", "input", from, to);
        _model.MoveEntry("missing", "input", 0, 1);

        Assert.False(_model.IsDirty);
    }

    [Fact]
    public void SetCombineAndIfSourceFails_StoreOnlyWhatDiffersFromTheDefault()
    {
        _model.Load(HelloWorld());

        _model.SetCombine("template", "input", InputCombine.Zip);
        _model.SetIfSourceFails("template", "input", SourceFailure.Continue);
        var changed = _model.ToDocument().Widgets.Single(widget => widget.Id == "template").Inputs!["input"];
        _model.SetCombine("template", "input", InputCombine.List);
        _model.SetIfSourceFails("template", "input", SourceFailure.Wait);
        _model.SetCombine("missing", "input", InputCombine.Zip);
        _model.SetIfSourceFails("missing", "input", SourceFailure.Stop);

        Assert.Equal((InputCombine.Zip, SourceFailure.Continue), (changed.Combine, changed.IfSourceFails));
        var reset = _model.ToDocument().Widgets.Single(widget => widget.Id == "template").Inputs!["input"];
        Assert.Equal((null, null), (reset.Combine, reset.IfSourceFails));
    }

    [Fact]
    public void MarkSaved_WithChangesAfterTheCopy_StaysDirty()
    {
        var node = _model.AddNode("flowchemy.text-input", 0, 0);
        var copy = _model.Changes;
        _model.SetLabel(node.Id, "Later");

        _model.MarkSaved(copy);
        Assert.True(_model.IsDirty);

        _model.MarkSaved(_model.Changes);
        Assert.False(_model.IsDirty);
    }

    [Fact]
    public void Viewport_ChangeIsSavedButNotAChange()
    {
        _model.Load(HelloWorld());

        _model.Viewport = new Viewport(10, 20, 0.5);

        Assert.False(_model.IsDirty);
        Assert.Equal(new Viewport(10, 20, 0.5), _model.ToDocument().Viewport);
    }

    [Fact]
    public void WidgetsTaking_TextOutput_ListsTheTypesWithAnInputForIt()
    {
        _model.Load(HelloWorld());

        var widgets = _model.WidgetsTaking(At("llm.response"));

        Assert.Contains(TestWidgets.TextOutput, widgets);
        Assert.Contains(TestWidgets.PromptTemplate, widgets);
        Assert.DoesNotContain(TestWidgets.TextInput, widgets);
        Assert.DoesNotContain(TestWidgets.DocumentSink, widgets);
    }

    [Fact]
    public void WidgetsTaking_UnknownOutput_IsEmpty()
    {
        _model.Load(HelloWorld());

        Assert.Empty(_model.WidgetsTaking(At("llm.nothing")));
        Assert.Empty(_model.WidgetsTaking(At("gone.text")));
    }

    [Fact]
    public void AddLinked_AddsTheWidgetLinkedToItsFirstInputThatTakesTheOutput()
    {
        _model.Load(HelloWorld());

        var node = _model.AddLinked(TestWidgets.TextOutput.TypeId, 100, 200, At("llm.response"));

        Assert.Equal((96d, 192d), (node.X, node.Y));
        Assert.Contains(new EditorLink(At("llm.response"), new PortAddress(node.Id, "text"), null), _model.Links);
        Assert.True(_model.IsDirty);
    }

    [Fact]
    public void AddLinked_TypeWithoutAnInputForTheOutput_ThrowsAndAddsNothing()
    {
        _model.Load(HelloWorld());

        Assert.Throws<InvalidOperationException>(() => _model.AddLinked(TestWidgets.TextInput.TypeId, 0, 0, At("llm.response")));
        Assert.Throws<InvalidOperationException>(() => _model.AddLinked(TestWidgets.TextOutput.TypeId, 0, 0, At("gone.text")));
        Assert.Equal(4, _model.Nodes.Count);
    }

    [Fact]
    public void EditorLink_Key_IncludesTheName()
    {
        Assert.Equal("a.text>b.input", new EditorLink(At("a.text"), At("b.input"), null).Key);
        Assert.Equal("a.text>b.input#tone", new EditorLink(At("a.text"), At("b.input"), "tone").Key);
    }

    internal static WorkflowDocument HelloWorld() => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("greeting", TestWidgets.TextInput, new JsonObject { ["value"] = "Hello" }),
            Node("tone", TestWidgets.TextInput, new JsonObject { ["value"] = "$var:Tone" }),
            Node("template", TestWidgets.PromptTemplate, new JsonObject { ["template"] = "Say {greeting}, {tone}." }) with
            {
                Inputs = new Dictionary<string, InputSettings> { ["input"] = new() { Names = ["greeting", "tone"] } },
                Label = "Greeting",
            },
            Node("llm", TestWidgets.LlmChat, new JsonObject { ["credential"] = "Echo", ["model"] = "echo" }),
        ],
        Links =
        [
            new Link("greeting.text", "template.input") { Name = "greeting" },
            new Link("tone.text", "template.input") { Name = "tone" },
            new Link("template.prompt", "llm.prompt"),
        ],
        Viewport = new Viewport(0, 0, 1),
    };

    private static WidgetNode Node(string id, Core.Descriptors.WidgetDescriptor descriptor, JsonObject? properties = null) => new()
    {
        Id = id,
        Type = descriptor.TypeId,
        Version = 1,
        Position = new Position(0, 0),
        Properties = properties,
    };
}
