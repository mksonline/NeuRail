using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The $onto: picker (M11.2c): choose, create one named after the project, open the map with the linked sources, health dots.</summary>
public sealed class OntologyPropertyEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.DataMap, TestWidgets.DataTable]);
    private readonly EditorSession _session;
    private readonly EditorNode _map;
    private readonly EditorNode _table;

    public OntologyPropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid()) { ProjectName = "Sales report" };
        _table = _model.AddNode("flowchemy.data-table", 0, 0);
        _map = _model.AddNode("flowchemy.data-map", 300, 0);
        _model.SetProperty(_table.Id, "connection", JsonValue.Create("Sales"));
        _model.Connect(new PortAddress(_table.Id, "source"), new PortAddress(_map.Id, "tables"));
        _session.SetDatabaseCredentials(["Sales"]);
        Render<MudPopoverProvider>();
    }

    [Fact]
    public void Registry_FindsTheOntologyEditor() =>
        Assert.Equal(typeof(OntologyPropertyEditor), new PropertyEditorRegistry().Find(Editors.Ontology));

    [Fact]
    public async Task NewOntology_CreatesOneNamedAfterTheProjectAndPicksIt()
    {
        _session.SetOntologies([Summary("Sales_report")]);
        var cut = RenderField(_map, "ontologyName");

        cut.On($"#{_map.Id}-ontologyName-new", each => each.Click());

        await cut.WaitForAssertionAsync(() => Assert.Equal("$onto:Sales_report_2", _model.Find(_map.Id)!.Properties["ontologyName"]?.GetValue<string>()));
        Assert.True(_session.Ontologies!.ContainsKey("Sales_report_2"));
    }

    [Fact]
    public void Chosen_OpenTheMap_LeavesTheLinkedSourcesAndNavigates()
    {
        var summary = Summary("Sales");
        _session.SetOntologies([summary]);
        _model.SetProperty(_map.Id, "ontologyName", JsonValue.Create("$onto:Sales"));
        var cut = RenderField(_map, "ontologyName");

        Assert.Equal("Open the map (1 source)", cut.Find($"#{_map.Id}-ontologyName-open").TextContent.Trim());
        cut.On($"#{_map.Id}-ontologyName-open", each => each.Click());

        Assert.EndsWith($"ontologies/{summary.Id}", Navigation.Uri, StringComparison.Ordinal);
        var (sources, _) = Services.GetRequiredService<OntologyMapLaunch>().Take(summary.Id);
        Assert.Equal([new OntologySourceDto("Sales")], sources);
    }

    [Fact]
    public void NoOntologies_SaysNewOntologyCreatesOne()
    {
        _session.SetOntologies([]);

        var cut = RenderField(_table, "ontology");

        Assert.Contains("No ontologies yet", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeCard_OntologyWithDrafts_ShowsAnAttentionDot()
    {
        _session.SetOntologies([Summary("Sales", drafts: 2)]);
        _model.SetProperty(_table.Id, "ontology", JsonValue.Create("$onto:Sales"));

        var cut = Render<NodeCard>(parameters => parameters.Add(card => card.Node, _model.Find(_table.Id)!).AddCascadingValue(_session));

        Assert.Contains("Sales has 2 drafts to confirm", cut.Find(".health-dot.attention").GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Null(_session.HealthOf(_model.Find(_map.Id)!));
    }

    private IRenderedComponent<PropertyField> RenderField(EditorNode node, string property) =>
        Render<PropertyField>(parameters => parameters
            .Add(field => field.Node, _model.Find(node.Id)!)
            .Add(field => field.Property, node.Descriptor!.Properties.Single(each => each.Id == property))
            .AddCascadingValue(_session));

    private static OntologySummaryDto Summary(string name, int drafts = 0) =>
        new(Guid.NewGuid(), name, null, 2, drafts, false, FakeNeuRailApi.Now, null);
}
