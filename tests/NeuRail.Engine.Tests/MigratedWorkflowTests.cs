using NeuRail.Core.Catalog;
using NeuRail.Core.Serialization;
using NeuRail.TestKit;
using NeuRail.Widgets.Inputs;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Engine.Tests;

/// <summary>A workflow upgraded by the widget migrations (DEC-099) is one the validator accepts: every moved link fits its ports.</summary>
public sealed class MigratedWorkflowTests
{
    [Fact]
    public void Validate_UpgradedV1Fixture_HasNoLinkIssues()
    {
        var assembly = typeof(TextInputWidget).Assembly;
        var migrations = new ServiceCollection().AddNeuRailWidgets(assembly).BuildServiceProvider().GetServices<IWidgetMigration>().ToList();
        var workflow = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1), new ProjectReadOptions { Migrations = migrations }).Project!.Workflows[0];

        var issues = new WorkflowValidator(WidgetCatalog.FromAssemblies([assembly])).Validate(workflow);

        Assert.DoesNotContain(issues, issue => issue.Path?.StartsWith("links", StringComparison.Ordinal) == true);
        var added = workflow.Widgets.Select((node, index) => (node, index)).Where(pair => pair.node.Id.EndsWith("-save", StringComparison.Ordinal)).Select(pair => $"widgets[{pair.index}]").ToList();
        Assert.Equal(5, added.Count);
        Assert.DoesNotContain(issues, issue => added.Any(path => issue.Path?.StartsWith(path, StringComparison.Ordinal) == true));
    }
}
