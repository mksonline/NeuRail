using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary>Corrections (DEC-093, spec §7): the <c>overrides</c> property, its JSON and its limits.</summary>
public sealed class OverrideTests
{
    private static readonly string Anchor = ArtifactHash.OfText("acme contract, line 4");

    private static Override Edit(string value = "2026-03-01") =>
        new("acme.effective-date", "value", OverrideAction.Edit, Anchor) { Value = value };

    [Fact]
    public void ToJson_ThenTryFromJson_RoundTrips()
    {
        var regenerate = new Override("acme.total", "value", OverrideAction.Regenerate, Anchor) { Hint = "the total on page 2" };

        foreach (var correction in new[] { Edit(), regenerate, new Override("acme.total", "value", OverrideAction.Reject, Anchor) })
        {
            Assert.True(Override.TryFromJson(correction.ToJson(), out var back));
            Assert.Equal(correction, back);
        }
    }

    [Fact]
    public void ToJson_WritesTheActionByName_AndLeavesOutEmptyFields()
    {
        var json = new Override("acme.total", "value", OverrideAction.Confirm, Anchor).ToJson();

        Assert.Equal("confirm", json["action"]!.GetValue<string>());
        Assert.False(json.ContainsKey("value"));
        Assert.False(json.ContainsKey("hint"));
    }

    [Theory]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "edit", "basedOn": "HASH" }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "shout", "basedOn": "HASH" }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "confirm", "basedOn": "not-a-hash" }""")]
    [InlineData("""{ "subject": "Acme Total", "kind": "value", "action": "confirm", "basedOn": "HASH" }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "confirm", "basedOn": "HASH", "extra": 1 }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "edit", "basedOn": "HASH", "value": 5 }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "action": "regenerate", "basedOn": "HASH", "hint": true }""")]
    [InlineData("""{ "subject": "acme.total", "kind": "value", "basedOn": "HASH" }""")]
    [InlineData("""[]""")]
    public void TryFromJson_Invalid_IsRefused(string json)
    {
        Assert.False(Override.TryFromJson(JsonNode.Parse(json.Replace("HASH", Anchor, StringComparison.Ordinal)), out var correction));
        Assert.Null(correction);
    }

    [Fact]
    public void Problem_TooLong_SaysWhat()
    {
        Assert.Contains("value", Edit(new string('x', Override.MaxValueLength + 1)).Problem(), StringComparison.Ordinal);
        Assert.Contains("hint", (Edit() with { Hint = new string('x', Override.MaxHintLength + 1) }).Problem(), StringComparison.Ordinal);
        Assert.NotNull((Edit() with { Action = (OverrideAction)42 }).Problem());
        Assert.Null(Edit().Problem());
    }

    [Theory]
    [InlineData(OverrideAction.Confirm, "confirm")]
    [InlineData(OverrideAction.Choose, "choose")]
    [InlineData(OverrideAction.Edit, "edit")]
    [InlineData(OverrideAction.Regenerate, "regenerate")]
    [InlineData(OverrideAction.Reject, "reject")]
    public void ActionName_IsTheJsonName(OverrideAction action, string expected) => Assert.Equal(expected, Override.ActionName(action));

    [Fact]
    public void Descriptor_OverridesProperty_UsesTheOverridesEditor()
    {
        var property = Assert.Single(WidgetDescriptor.Create(typeof(CorrectedWidget)).Properties);

        Assert.Equal(("overrides", Editors.Overrides, "overrides"), (property.Id, property.Editor, property.ValueType));
    }

    [Fact]
    public void Bind_ThenCapture_RoundTrips()
    {
        WidgetAssert.RoundTrips<CorrectedWidget>(w => w.Overrides = [Edit(), new Override("acme.total", "value", OverrideAction.Confirm, Anchor)]);
        Assert.False(WidgetPropertyBinder.Capture(new CorrectedWidget()).ContainsKey("overrides"));
    }

    [Fact]
    public void Bind_NotACorrection_ReportsTheProperty()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new CorrectedWidget(), JsonNode.Parse("""{ "overrides": [{ "subject": "x" }] }""")!.AsObject()));

        Assert.Equal((IssueCodes.InvalidPropertyValue, "overrides"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Bind_TooMany_IsRefused()
    {
        var many = new JsonArray([.. Enumerable.Range(0, Override.MaxPerWidget + 1).Select(_ => (JsonNode)Edit().ToJson())]);

        Assert.NotEmpty(WidgetPropertyBinder.Bind(new CorrectedWidget(), new JsonObject { ["overrides"] = many }));
    }

    [Fact]
    public void Overrides_RoundTripInTheWorkflowJson()
    {
        var widget = new CorrectedWidget { Overrides = [Edit(), new Override("acme.total", "value", OverrideAction.Regenerate, Anchor) { Hint = "page 2" }] };
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "extract", Type = "test.corrected", Version = 1, Position = new Position(0, 0), Properties = WidgetPropertyBinder.Capture(widget) }],
        };

        var json = WorkflowSerializer.Write(workflow);
        var back = WorkflowSerializer.Read(json);
        var copy = new CorrectedWidget();

        Assert.Contains("\"basedOn\"", json, StringComparison.Ordinal);
        Assert.Empty(back.Issues);
        Assert.Equal(json, WorkflowSerializer.Write(back.Workflow!));
        Assert.Empty(WidgetPropertyBinder.Bind(copy, back.Workflow!.Widgets[0].Properties!));
        Assert.Equal(widget.Overrides, copy.Overrides);
    }
}
