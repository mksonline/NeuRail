using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>M7 Core additions: a tool reference stored as the tool's name, and the components a widget requires.</summary>
public sealed class ToolRefTests
{
    [Fact]
    public void ToolRef_NameOrNothing_ReportsEmptiness()
    {
        Assert.Equal("Word Count", new ToolRef("Word Count").ToString());
        Assert.True(default(ToolRef).IsEmpty);
        Assert.True(new ToolRef(" ").IsEmpty);
        Assert.Equal(string.Empty, default(ToolRef).ToString());
    }

    [Fact]
    public void Bind_ToolName_SetsTheReference()
    {
        var widget = new ToolUserWidget();

        var issues = WidgetPropertyBinder.Bind(widget, JsonNode.Parse("""{ "tool": "Word Count", "folder": "a/b" }""")!.AsObject());

        Assert.Empty(issues);
        Assert.Equal((new ToolRef("Word Count"), "a/b"), (widget.Tool, widget.Folder));
    }

    [Fact]
    public void Bind_ToolNotAString_ReportsTheExpectedShape()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new ToolUserWidget(), JsonNode.Parse("""{ "tool": 5 }""")!.AsObject()));

        Assert.Equal("tool", issue.Path);
        Assert.Contains("a tool name", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bind_ThenCapture_RoundTrips()
    {
        WidgetAssert.RoundTrips<ToolUserWidget>(w =>
        {
            w.Tool = new ToolRef("Word Count");
            w.Folder = "reports";
        });
        Assert.False(WidgetPropertyBinder.Capture(new ToolUserWidget()).ContainsKey("tool"));
    }

    [Fact]
    public void Validate_NoTool_IsRequired()
    {
        var issue = Assert.Single(WidgetValidator.Validate(new ToolUserWidget()));

        Assert.Equal((IssueCodes.RequiredPropertyMissing, "tool"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Descriptor_ToolAndPath_UseTheirEditors_AndListTheRequirements()
    {
        var descriptor = WidgetDescriptor.Create(typeof(ToolUserWidget));

        Assert.Equal([("tool", Editors.Tool), ("folder", Editors.Path)], descriptor.Properties.Select(property => (property.Id, property.Editor)));
        Assert.Equal(
            [new RequirementDescriptor("python", "3.10", "Runs scripts.", "Use PowerShell.", false), new RequirementDescriptor("ocr", null, null, null, true)],
            descriptor.Requirements);
    }

    [Theory]
    [InlineData("""{ "tool": "Word Count", "folder": "Not a tool" }""", "Word Count")]
    [InlineData("""{ "tool": " " }""", null)]
    [InlineData("""{ "tool": 5 }""", null)]
    [InlineData("{}", null)]
    public void NamedTools_OneToolProperty_GivesItsNameAndPlace(string properties, string? expected)
    {
        var named = WidgetDescriptor.Create(typeof(ToolUserWidget)).NamedTools(JsonNode.Parse(properties)!.AsObject());

        Assert.Equal(expected is null ? [] : [new NamedTool(expected, "tool", "tool")], named);
    }
}
