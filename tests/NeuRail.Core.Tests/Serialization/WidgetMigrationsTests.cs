using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Serialization;

/// <summary>
/// Widget migrations (DEC-099, <c>WORKFLOW_FORMAT.md</c> §6): one version at a time, one FCH3005 per node, nothing done
/// twice, and never past the widget cap.
/// </summary>
public sealed class WidgetMigrationsTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Chain = [new Rename(1), new Rename(2)];

    [Fact]
    public void Apply_OldNode_UpgradesThroughEveryVersionWithOneInfo()
    {
        var issues = new List<ValidationIssue>();

        var upgraded = WidgetMigrations.Apply(Workflow(Node("a", 1), Node("b", 3)), Chain, issues);

        var node = upgraded.Widgets[0];
        Assert.Equal((3, "v1 v2"), (node.Version, node.Properties!["renamed"]!.GetValue<string>()));
        var issue = Assert.Single(issues);
        Assert.Equal((IssueCodes.WidgetMigrated, IssueSeverity.Info, "widgets[0]"), (issue.Code, issue.Severity, issue.Path));
        Assert.Equal("Widget \"a\" was version 1 and is now version 3. Renamed from 1. Renamed from 2.", issue.Message);
        Assert.Equal(3, upgraded.Widgets[1].Version);
    }

    [Fact]
    public void Apply_Twice_ChangesNothingTheSecondTime()
    {
        var once = WidgetMigrations.Apply(Workflow(Node("a", 1)), Chain, []);
        var issues = new List<ValidationIssue>();

        var twice = WidgetMigrations.Apply(once, Chain, issues);

        Assert.Same(once, twice);
        Assert.Empty(issues);
    }

    [Fact]
    public void Apply_NoMigrations_ReturnsTheSameWorkflow()
    {
        var workflow = Workflow(Node("a", 1));

        Assert.Same(workflow, WidgetMigrations.Apply(workflow, [], []));
    }

    [Fact]
    public void Apply_UpgradeAddsAWidgetPastTheCap_WarnsAndKeepsTheNode()
    {
        var issues = new List<ValidationIssue>();

        var result = WidgetMigrations.Apply(Workflow(Node("a", 1)), [new AddsWidget()], issues, maxWidgets: 1, pathPrefix: "workflows[2].");

        Assert.Equal(1, Assert.Single(result.Widgets).Version);
        var issue = Assert.Single(issues);
        Assert.Equal((IssueSeverity.Warning, "workflows[2].widgets[0]"), (issue.Severity, issue.Path));
        Assert.Contains("the workflow is full", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_LongChain_StopsAfterMaxSteps()
    {
        var issues = new List<ValidationIssue>();

        var result = WidgetMigrations.Apply(Workflow(Node("a", 1)), [.. Enumerable.Range(1, 30).Select(from => new Rename(from))], issues);

        Assert.Equal(1 + WidgetMigrations.MaxSteps, result.Widgets[0].Version);
        Assert.Single(issues);
    }

    [Fact]
    public void Read_ProjectFile_AppliesMigrationsPerWorkflowWithItsPath()
    {
        var project = new ProjectDocument
        {
            Name = "P",
            Workflows = [Workflow(Node("a", 3)), Workflow(Node("b", 1)) with { Id = "second", Name = "Second" }],
        };
        var text = ProjectSerializer.Write(project);

        var read = ProjectSerializer.Read(text, new ProjectReadOptions { Migrations = Chain });

        Assert.Equal(3, read.Project!.Workflows[1].Widgets[0].Version);
        Assert.Equal("workflows[1].widgets[0]", Assert.Single(read.Issues, issue => issue.Code == IssueCodes.WidgetMigrated).Path);
    }

    private static WidgetNode Node(string id, int version) =>
        new() { Id = id, Type = "test.renamed", Version = version, Position = new Position(0, 0), Properties = new JsonObject() };

    private static WorkflowDocument Workflow(params WidgetNode[] nodes) => new() { Id = "main", Name = "Main", Widgets = nodes };

    [Fact]
    public void Apply_LongMigrationMessage_IsCut()
    {
        var issues = new List<ValidationIssue>();

        WidgetMigrations.Apply(Workflow(Node("a", 1)), [new Wordy()], issues);

        var message = Assert.Single(issues).Message;
        Assert.StartsWith("Widget \"a\" was version 1 and is now version 2. xxxx", message, StringComparison.Ordinal);
        Assert.InRange(message.Length, 100, 100 + WidgetMigrations.MaxMessageLength);
    }

    // Appends "v<from>" to a property, so the order of the steps shows.
    private sealed class Rename(int from) : IWidgetMigration
    {
        public string WidgetType => "test.renamed";

        public int FromVersion => from;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
        {
            var properties = node.Properties!.DeepClone().AsObject();
            properties["renamed"] = ((properties["renamed"]?.GetValue<string>() ?? string.Empty) + $" v{from}").Trim();
            return new(workflow with { Widgets = [.. workflow.Widgets.Select(candidate => candidate.Id == node.Id ? candidate with { Properties = properties } : candidate)] }, $"Renamed from {from}.");
        }
    }

    private sealed class AddsWidget : IWidgetMigration
    {
        public string WidgetType => "test.renamed";

        public int FromVersion => 1;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) =>
            new(workflow with { Widgets = [.. workflow.Widgets, node with { Id = node.Id + "-2" }] }, "Added one.");
    }

    private sealed class Wordy : IWidgetMigration
    {
        public string WidgetType => "test.renamed";

        public int FromVersion => 1;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) => new(workflow, new string('x', 5000));
    }
}
