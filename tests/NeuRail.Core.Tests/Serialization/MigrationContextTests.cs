using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Serialization;

/// <summary>
/// What a widget upgrade knows of the project (DEC-172): its agents and the assistants' saved setups, and the agents the
/// read made, which a project file takes into its Configuration and a workflow read hands to its caller.
/// </summary>
public sealed class MigrationContextTests
{
    private static AgentDefinition Analyst => new() { Name = "Analyst", Assistant = "Local", Model = "m" };

    [Fact]
    public void Adopt_AgentTheProjectHas_ReturnsItAndMakesNone()
    {
        var context = new MigrationContext([Analyst]);

        var adopted = context.Adopt(Analyst with { Name = "Whatever" });

        Assert.Equal("Analyst", adopted!.Name);
        Assert.Empty(context.Made);
        Assert.Single(context.Agents);
    }

    [Fact]
    public void Adopt_NewWork_MakesAnAgentWithAFreeNameOnce()
    {
        var context = new MigrationContext([Analyst]);

        var first = context.Adopt(Analyst with { Model = "other" });
        var again = context.Adopt(Analyst with { Name = "Third", Model = "other" });

        Assert.Equal(("Analyst 2", "Analyst 2"), (first!.Name, again!.Name));
        Assert.Equal(["Analyst 2"], context.Made.Select(agent => agent.Name));
        Assert.Equal(["Analyst", "Analyst 2"], context.Agents.Select(agent => agent.Name));
    }

    [Fact]
    public void Adopt_SettingsNobodyChecked_MakesAnAgentWithinTheRules()
    {
        var context = new MigrationContext();

        var made = context.Adopt(Analyst with { Name = " Two\nlines ", Temperature = 9, MaxSteps = 0, Instructions = "Use sk-abcdefghijklmnopqrstuvwx." });

        Assert.Null(made!.Problem());
        Assert.Equal(("Twolines", 2d, 1, null), (made.Name, made.Temperature, made.MaxSteps, made.Instructions));
        Assert.Same(made, Assert.Single(context.Made));
    }

    [Fact]
    public void Adopt_ProjectHoldsAsManyAgentsAsItMay_MakesNoneButStillFindsOneThatDoesTheWork()
    {
        var full = Enumerable.Range(0, AgentDefinition.MaxPerProject).Select(i => Analyst with { Name = $"A{i}", Model = $"m{i}" }).ToList();
        var context = new MigrationContext(full);

        Assert.Null(context.Adopt(Analyst with { Model = "new" }));
        Assert.Equal("A7", context.Adopt(Analyst with { Model = "m7" })!.Name);
        Assert.Empty(context.Made);
        Assert.Equal(AgentDefinition.MaxPerProject, context.Agents.Count);
    }

    [Fact]
    public void SavedSetup_ByAssistantName_IgnoresCaseAndUnknownOnes()
    {
        var context = new MigrationContext(null, [Analyst, null!, Analyst with { Name = string.Empty }]);

        Assert.Equal("m", context.SavedSetup("ANALYST")!.Model);
        Assert.Null(context.SavedSetup("Other"));
        Assert.Null(context.SavedSetup(" "));
        Assert.Null(new MigrationContext().SavedSetup("Analyst"));
    }

    [Fact]
    public void Apply_MigrationThatAdoptsAnAgent_ReachesTheContextAndTheOldOverloadStillWorks()
    {
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("a"), Node("b")] };
        var context = new MigrationContext();

        var upgraded = WidgetMigrations.Apply(workflow, [new NamesAnAgent()], [], context);
        var plain = WidgetMigrations.Apply(workflow, [new NamesAnAgent()], []);

        Assert.Equal(["Helper", "Helper"], upgraded.Widgets.Select(node => node.Properties!["agent"]!.GetValue<string>()));
        Assert.Equal("Helper", Assert.Single(context.Made).Name);
        Assert.All(plain.Widgets, node => Assert.Equal(2, node.Version));
    }

    [Fact]
    public void Migrate_MigrationThatKnowsNoContext_IsCalledWithoutIt()
    {
        IWidgetMigration old = new Plain();
        var node = Node("a");
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [node] };

        var result = old.Migrate(workflow, node, new MigrationContext());

        Assert.Equal("Plain.", result.Message);
    }

    [Fact]
    public void ReadProject_MigrationMakesAgents_PutsThemIntoTheFilesConfigurationAfterItsOwn()
    {
        var project = new ProjectDocument
        {
            Name = "Old",
            Configuration = new ProjectConfiguration { WidgetTimeoutSeconds = 30, Agents = [Analyst] },
            Workflows = [new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("a")] }, new WorkflowDocument { Id = "second", Name = "Second", Widgets = [Node("b")] }],
        };

        var read = ProjectSerializer.Read(ProjectSerializer.Write(project), new ProjectReadOptions { Migrations = [new NamesAnAgent()], SavedSetups = [Analyst with { Name = "Local" }] });

        Assert.True(read.Succeeded);
        Assert.Equal(["Analyst", "Helper"], read.Project!.Configuration!.Agents!.Select(agent => agent.Name));
        Assert.Equal(30, read.Project.Configuration.WidgetTimeoutSeconds);
        Assert.Equal(2, read.Issues.Count(issue => issue.Code == IssueCodes.WidgetMigrated));
        var again = ProjectSerializer.Read(ProjectSerializer.Write(read.Project), new ProjectReadOptions { Migrations = [new NamesAnAgent()] });
        Assert.Empty(again.Issues);
    }

    [Fact]
    public void ReadProject_NoConfigurationAndAMadeAgent_GetsOne()
    {
        var project = new ProjectDocument { Name = "Old", Workflows = [new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("a")] }] };

        var read = ProjectSerializer.Read(ProjectSerializer.Write(project), new ProjectReadOptions { Migrations = [new NamesAnAgent()] });

        Assert.Equal("Helper", Assert.Single(read.Project!.Configuration!.Agents!).Name);
    }

    [Fact]
    public void ReadWorkflow_MigrationMakesAgents_HandsThemToTheCallerAndKnowsTheProjects()
    {
        var text = WorkflowSerializer.Write(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Node("a")] });

        var fresh = WorkflowSerializer.Read(text, new ProjectReadOptions { Migrations = [new NamesAnAgent()] });
        var known = WorkflowSerializer.Read(text, new ProjectReadOptions { Migrations = [new NamesAnAgent()], Agents = [new AgentDefinition { Name = "Mine", Assistant = "Local" }] });
        var none = WorkflowSerializer.Read(text);

        Assert.Equal("Helper", Assert.Single(fresh.Agents).Name);
        Assert.Empty(known.Agents);
        Assert.Equal("Mine", known.Workflow!.Widgets[0].Properties!["agent"]!.GetValue<string>());
        Assert.Empty(none.Agents);
    }

    private static WidgetNode Node(string id) => new() { Id = id, Type = "test.asks", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["assistant"] = "Local" } };

    // As a model widget's upgrade does: its assistant becomes an agent of the project, which it then names.
    private sealed class NamesAnAgent : IWidgetMigration
    {
        public string WidgetType => "test.asks";

        public int FromVersion => 1;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) => Migrate(workflow, node, new MigrationContext());

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node, MigrationContext context)
        {
            var agent = context.Adopt(new AgentDefinition { Name = "Helper", Assistant = node.Properties!["assistant"]!.GetValue<string>() })!;
            var after = node with { Properties = new JsonObject { ["agent"] = agent.Name } };
            return new(workflow with { Widgets = [.. workflow.Widgets.Select(each => each.Id == node.Id ? after : each)] }, "It names an agent.");
        }
    }

    private sealed class Plain : IWidgetMigration
    {
        public string WidgetType => "test.asks";

        public int FromVersion => 1;

        public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) => new(workflow, "Plain.");
    }
}
