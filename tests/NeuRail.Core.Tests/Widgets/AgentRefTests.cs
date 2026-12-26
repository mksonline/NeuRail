using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>
/// M36 Core additions (DEC-172): an agent reference stored as the agent's name, the <c>agent</c> data type, and the
/// agents and tools a descriptor finds in a node's properties.
/// </summary>
public sealed class AgentRefTests
{
    private static readonly WidgetDescriptor Descriptor = WidgetDescriptor.Create(typeof(AgentUserWidget));

    private static readonly AgentDefinition[] Agents =
    [
        new() { Name = "Analyst", Assistant = "Local", Tools = ["totals", " ", "find_order"] },
        new() { Name = "Judge", Assistant = "Local" },
    ];

    [Fact]
    public void AgentRef_NameOrNothing_ReportsEmptiness()
    {
        Assert.Equal("Analyst", new AgentRef("Analyst").ToString());
        Assert.True(default(AgentRef).IsEmpty);
        Assert.True(new AgentRef(" ").IsEmpty);
        Assert.Equal(string.Empty, default(AgentRef).ToString());
    }

    [Fact]
    public void Bind_AgentName_SetsTheReference()
    {
        var widget = new AgentUserWidget();

        var issues = WidgetPropertyBinder.Bind(widget, JsonNode.Parse("""{ "agent": "Analyst", "judge": "Judge" }""")!.AsObject());

        Assert.Empty(issues);
        Assert.Equal((new AgentRef("Analyst"), new AgentRef("Judge")), (widget.Agent, widget.Judge));
    }

    [Fact]
    public void Bind_AgentNotAString_ReportsTheExpectedShape()
    {
        var issue = Assert.Single(WidgetPropertyBinder.Bind(new AgentUserWidget(), JsonNode.Parse("""{ "agent": 5 }""")!.AsObject()));

        Assert.Equal("agent", issue.Path);
        Assert.Contains("the name of an agent of the project", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bind_ThenCapture_RoundTrips()
    {
        WidgetAssert.RoundTrips<AgentUserWidget>(w => w.Agent = new AgentRef("Analyst"));
        var captured = WidgetPropertyBinder.Capture(new AgentUserWidget { Agent = new AgentRef("Analyst") });

        Assert.Equal("Analyst", captured["agent"]!.GetValue<string>());
        Assert.False(captured.ContainsKey("judge"));
    }

    [Fact]
    public void Validate_NoAgent_IsRequired()
    {
        var issue = Assert.Single(WidgetValidator.Validate(new AgentUserWidget()));

        Assert.Equal((IssueCodes.RequiredPropertyMissing, "agent"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Descriptor_AgentProperties_UseTheAgentEditorAndValueType()
    {
        Assert.Equal(
            [("agent", Editors.Agent, "agent", true), ("judge", Editors.Agent, "agent", false), ("tool", Editors.Tool, "tool", false)],
            Descriptor.Properties.Select(property => (property.Id, property.Editor, property.ValueType, property.Required)));
    }

    [Fact]
    public void DataType_Agent_IsBuiltInAndCarriesAnAgent()
    {
        Assert.Equal(("agent", typeof(AgentDefinition), "Agent"), (BuiltInDataTypes.Agent.Id, BuiltInDataTypes.Agent.ClrType, BuiltInDataTypes.Agent.Name));
        Assert.Same(BuiltInDataTypes.Agent, DataTypeRegistry.Default.FindById("agent"));
        Assert.Same(BuiltInDataTypes.Agent, DataTypeRegistry.Default.Find(typeof(AgentDefinition)));
        Assert.Null(DataTypeRegistry.Default.FindConverter("agent", "text"));
    }

    [Theory]
    [InlineData("""{ "agent": " Analyst ", "judge": "Judge" }""", "Analyst@agent,Judge@judge")]
    [InlineData("""{ "judge": "Judge", "tool": "Analyst" }""", "Judge@judge")]
    [InlineData("""{ "agent": " ", "judge": 5 }""", "")]
    [InlineData("{}", "")]
    public void NamedAgents_AgentProperties_GiveTheNamesAndTheirPlaces(string properties, string expected)
    {
        var named = Descriptor.NamedAgents(JsonNode.Parse(properties)!.AsObject());

        Assert.Equal(expected, string.Join(',', named.Select(each => $"{each.Name}@{each.PropertyId}")));
    }

    [Fact]
    public void NamedAgents_NoProperties_GivesNone() => Assert.Empty(Descriptor.NamedAgents(null));

    [Fact]
    public void NamedTools_WithAgents_AddsEachNamedAgentsToolsAtItsProperty()
    {
        var properties = JsonNode.Parse("""{ "agent": "analyst", "judge": "Judge", "tool": "word_count" }""")!.AsObject();

        var named = Descriptor.NamedTools(properties, Agents);

        Assert.Equal(
            [new NamedTool("word_count", "tool", "tool"), new NamedTool("totals", "agent", "agent"), new NamedTool("find_order", "agent", "agent")],
            named);
    }

    [Fact]
    public void NamedTools_AgentTheProjectLacksOrNoAgents_GivesTheWidgetsOwnOnly()
    {
        var properties = JsonNode.Parse("""{ "agent": "Gone", "tool": "word_count" }""")!.AsObject();

        Assert.Equal([new NamedTool("word_count", "tool", "tool")], Descriptor.NamedTools(properties, Agents));
        Assert.Equal([new NamedTool("word_count", "tool", "tool")], Descriptor.NamedTools(properties, null));
        Assert.Empty(Descriptor.NamedTools(null, Agents));
    }

    [Widget("test.agent-user", "Agent User", "Testing")]
    private sealed class AgentUserWidget : WidgetBase
    {
        [Property("Agent", Required = true)]
        public AgentRef Agent { get; set; }

        [Property("Judge")]
        public AgentRef Judge { get; set; }

        [Property("Tool")]
        public ToolRef Tool { get; set; }

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
