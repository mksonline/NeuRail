using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.TestKit.SampleWidgets;

namespace NeuRail.Engine.Tests;

/// <summary>Builds small workflows for engine tests from the sample widgets.</summary>
internal static class Workflows
{
    /// <summary>Every sample widget the engine tests use.</summary>
    public static WidgetCatalog Catalog { get; } = new(
    [
        typeof(SourceWidget), typeof(DocumentsWidget), typeof(JoinWidget), typeof(UpperWidget), typeof(SinkWidget),
        typeof(DocumentsSinkWidget), typeof(NumberWidget), typeof(QuietWidget), typeof(PickyWidget), typeof(WhoWidget),
        typeof(FailingWidget), typeof(RefusingWidget), typeof(WaitingWidget), typeof(CollectWidget), typeof(NamedWidget),
        typeof(FlakyWidget), typeof(SlowWidget), typeof(CallWidget), typeof(RememberWidget), typeof(AssistedWidget), typeof(LeakyWidget), typeof(TracingWidget),
        typeof(NeedyWidget), typeof(CodedWidget), typeof(PlannerWidget), typeof(StoreReaderWidget), typeof(FileReaderWidget), typeof(FolderListerWidget), typeof(FileWriterWidget), typeof(ReporterWidget), typeof(DrawerWidget), typeof(FailingReporterWidget), typeof(KnowledgeWidget), typeof(AskWidget), typeof(TwoOutputsWidget), typeof(TableWidget), typeof(TableSourceWidget), typeof(DoubleWidget), typeof(ChartSinkWidget), typeof(FileMakerWidget), typeof(LabelKeeperWidget), typeof(AmountWidget), typeof(AmountReaderWidget), typeof(FileTableWidget), typeof(AskingWidget), typeof(WaitingToolsWidget), typeof(AgentedWidget),
    ]);

    public static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    public static WorkflowDocument Workflow(IEnumerable<WidgetNode> widgets, params (string From, string To)[] links) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [.. widgets],
        Links = [.. links.Select(link => new Link(link.From, link.To))],
    };

    /// <summary>A workflow named "main" with <paramref name="widgets"/> and <paramref name="links"/>, for links that carry a name.</summary>
    public static WorkflowDocument WorkflowOf(IEnumerable<WidgetNode> widgets, params Link[] links) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [.. widgets],
        Links = [.. links],
    };

    /// <summary><paramref name="node"/> with settings for its input <paramref name="port"/>.</summary>
    public static WidgetNode WithInput(this WidgetNode node, string port, InputCombine? combine = null, SourceFailure? ifSourceFails = null) =>
        node with { Inputs = new Dictionary<string, InputSettings>(StringComparer.Ordinal) { [port] = new() { Combine = combine, IfSourceFails = ifSourceFails } } };
}
