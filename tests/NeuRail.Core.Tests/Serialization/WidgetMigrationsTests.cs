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

    // DEC-160: a migration may remove its node or give it another type; notes are placed after every removal.
    [Fact]
    public void Apply_NodeRemovedOrRetyped_SaysSo_AtTheWidgetsPlaceAfterwards()
    {
        var issues = new List<ValidationIssue>();
        var workflow = Workflow(Node("gone", 1) with { Type = "test.gone" }, Node("old", 7) with { Type = "test.old", Label = "Old one" }, Node("a", 1));

        var result = WidgetMigrations.Apply(workflow, [new Removes("a"), new Retypes(), .. Chain], issues);

        Assert.Equal([("old", "test.renamed", 3), ("a", "test.renamed", 3)], result.Widgets.Select(node => (node.Id, node.Type, node.Version)));
        Assert.Equal(["widgets[0]", "widgets[1]", "widgets[1]"], issues.Select(issue => issue.Path));
        Assert.Equal("Widget \"Old one\" (test.old) is now test.renamed, version 3. Retyped. Renamed from 2.", issues[0].Message);
        Assert.Equal("Widget \"gone\" isn't needed any more and was removed. Gone.", issues[2].Message); // It waited for the others.
    }

    [Fact]
    public void Apply_NodeRemovedWithNothingTakingOver_HasNoPlace()
    {
        var issues = new List<ValidationIssue>();

        var result = WidgetMigrations.Apply(Workflow(Node("gone", 1) with { Type = "test.gone" }), [new Removes(null)], issues);

        Assert.Empty(result.Widgets);
        Assert.Null(Assert.Single(issues).Path);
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

    [Fact]
    public void Apply_NodeAMigrationCantHandle_StaysAsItWas_AndTheOthersAreUpgraded()
    {
        // "renamed" is a number here, which the migration reads as text: what a file holds is anyone's.
        var issues = new List<ValidationIssue>();
        var odd = Node("a", 1) with { Properties = new JsonObject { ["renamed"] = 5 } };

        var workflow = WidgetMigrations.Apply(Workflow(odd, Node("b", 1)), Chain, issues);

        Assert.Same(odd, workflow.Widgets[0]);
        Assert.Equal(3, workflow.Widgets[1].Version);
        var warning = Assert.Single(issues, issue => issue.Severity == IssueSeverity.Warning);
        Assert.Equal((IssueCodes.WidgetMigrated, "widgets[0]"), (warning.Code, warning.Path));
        Assert.Contains("couldn't be upgraded", warning.Message, StringComparison.Ordinal);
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

    private sealed class Removes(string? takenOverBy) : IWidgetMigration
    {
        public string WidgetType => "test.gone";

        public int FromVersion => 1;

        public bool AfterOthers => true;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) =>
            new(workflow with { Widgets = [.. workflow.Widgets.Where(candidate => candidate.Id != node.Id)] }, "Gone.") { TakenOverBy = takenOverBy };
    }

    // From version 7 of one type to version 2 of another, whose own upgrade then follows.
    private sealed class Retypes : IWidgetMigration
    {
        public string WidgetType => "test.old";

        public int FromVersion => 7;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) =>
            new(workflow with { Widgets = [.. workflow.Widgets.Select(candidate => candidate.Id == node.Id ? candidate with { Type = "test.renamed", Version = 2 } : candidate)] }, "Retyped.");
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
