using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NeuRail.Core.Tests.Widgets;

/// <summary>A list of tools as a property (R7.6), and the approval a widget asks for (R7.7).</summary>
public sealed class ToolListTests
{
    private static readonly WidgetDescriptor Descriptor = WidgetDescriptor.Create(typeof(ToolListWidget));

    [Fact]
    public void Bind_ThenCapture_RoundTripsInOrder()
    {
        WidgetAssert.RoundTrips<ToolListWidget>(w => w.Tools = [new("find_order"), new("add_note")]);

        var saved = WidgetPropertyBinder.Capture(new ToolListWidget { Tools = [new("find_order"), new("add_note")] });
        Assert.Equal("""{"tools":["find_order","add_note"]}""", saved.ToJsonString());
        Assert.False(WidgetPropertyBinder.Capture(new ToolListWidget()).ContainsKey("tools"));
    }

    [Theory]
    [InlineData("\"find_order\"")]
    [InlineData("[1]")]
    [InlineData("[[\"find_order\"]]")]
    [InlineData("{}")]
    public void Bind_AnythingButNames_IsRefused(string value)
    {
        var widget = new ToolListWidget();

        var issue = Assert.Single(WidgetPropertyBinder.Bind(widget, new JsonObject { ["tools"] = JsonNode.Parse(value) }));

        Assert.Equal("tools", issue.Path);
        Assert.Contains("a list of at most 20 tool names", issue.Message, StringComparison.Ordinal);
        Assert.Empty(widget.Tools);
    }

    [Theory]
    [InlineData(ToolRef.MaxPerWidget, 0)]
    [InlineData(ToolRef.MaxPerWidget + 1, 1)]
    public void Bind_MoreThanTheMost_IsRefused(int count, int issues) =>
        Assert.Equal(issues, WidgetPropertyBinder.Bind(new ToolListWidget(), new JsonObject { ["tools"] = Names(count) }).Count);

    [Fact]
    public void NamedTools_ListAndOneTool_GivesEachWithItsPlace()
    {
        var named = Descriptor.NamedTools(new JsonObject { ["tools"] = new JsonArray("find_order", " ", 5, "add_note"), ["last"] = "Count" });

        Assert.Equal([new NamedTool("find_order", "tools", "tools[0]"), new NamedTool("add_note", "tools", "tools[3]"), new NamedTool("Count", "last", "last")], named);
    }

    [Fact]
    public void NamedTools_MoreThanTheMost_StillGivesThemAll() =>
        Assert.Equal(ToolRef.MaxPerWidget + 5, Descriptor.NamedTools(new JsonObject { ["tools"] = Names(ToolRef.MaxPerWidget + 5) }).Count());

    [Fact]
    public void Descriptor_List_UsesItsEditor()
    {
        Assert.Equal([("tools", Editors.Tools), ("last", Editors.Tool)], Descriptor.Properties.Select(property => (property.Id, property.Editor)));
        Assert.Empty(WidgetValidator.Validate(new ToolListWidget()));
        Assert.Equal(IssueCodes.RequiredPropertyMissing, Assert.Single(WidgetValidator.Validate(new NeedsToolsWidget<int>())).Code);
    }

    [Theory]
    [InlineData(typeof(ListAsTextWidget<int>))]
    [InlineData(typeof(TextAsListWidget<int>))]
    public void Descriptor_WrongEditor_Throws(Type widget) => Assert.Throws<InvalidOperationException>(() => WidgetDescriptor.Create(widget));

    [Fact]
    public async Task Context_ThatKnowsNoApproval_AlwaysSaysNo()
    {
        IWidgetContext context = new PlainContext();

        Assert.Equal(ApprovalAnswer.NobodyToAsk, await context.RequestApprovalAsync(new ApprovalRequest("add_note", new Dictionary<string, string>()), TestContext.Current.CancellationToken));
        Assert.Equal(default, ApprovalAnswer.NobodyToAsk);
        context.ReportToolCall(new ToolCallEntry("1", "add_note", ToolCallState.Started));
        Assert.True(new ApprovalRequest("add_note", new Dictionary<string, string>()).MayUseNetwork);
    }

    private static JsonArray Names(int count) => [.. Enumerable.Range(1, count).Select(number => JsonValue.Create($"tool_{number}"))];

    [Widget("test.needs-tools", "Needs Tools", "Testing")]
    private sealed class NeedsToolsWidget<T> : WidgetBase
    {
        [Property("Tools", Required = true)]
        public IReadOnlyList<ToolRef> Tools { get; set; } = [];

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    // Generic, so assembly scans skip them. A tool kept as plain text would slip past the project's confirmation, so neither way round is allowed.
    [Widget("test.list-as-text", "List As Text", "Testing")]
    private sealed class ListAsTextWidget<T> : WidgetBase
    {
        [Property("Tools", Editor = Editors.MultilineText)]
        public IReadOnlyList<ToolRef> Tools { get; set; } = [];

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Widget("test.text-as-list", "Text As List", "Testing")]
    private sealed class TextAsListWidget<T> : WidgetBase
    {
        [Property("Tools", Editor = Editors.Tools)]
        public string Tools { get; set; } = string.Empty;

        protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    // A context written before the approval existed.
    private sealed class PlainContext : IWidgetContext
    {
        public IServiceProvider Services { get; } = new ServiceCollection().BuildServiceProvider();

        public ILogger Logger { get; } = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public RunInfo Run { get; } = new("run", "workspace", "widget");

        public T? Get<T>(Input<T> port) => default;

        public IReadOnlyList<T> GetAll<T>(Input<T> port) => [];

        public void Set<T>(Output<T> port, T value)
        {
        }

        public void Publish<T>(T value, string? title = null)
        {
        }
    }
}
