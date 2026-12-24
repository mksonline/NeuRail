using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The panel beside the graph (M18.2): the whole ontology, a thing or a link, in its three tabs.</summary>
public sealed partial class OntologyPanelTests : ClientTestContext
{
    private readonly BunitJSModuleInterop _module;
    private readonly OntologyPicture _picture = new();
    private readonly OntologyEditorModel _model = new();
    private OntologySelection _selection = OntologySelection.Whole;
    private OntologySampleReport? _report;
    private int _addSource;

    public OntologyPanelTests()
    {
        _module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        _module.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();
    }

    [Fact]
    public void Whole_ListsThingsAndLinksAndTheRing()
    {
        var cut = Show(OntologySamples.HrYaml);

        Assert.Equal("The whole ontology", cut.Find("#panel-title").TextContent);
        Assert.Equal("Chat understands 2 of 2 things", cut.Find("#overview-coverage").TextContent);
        Assert.Equal(2, cut.FindAll("#overview-things li").Count);
        Assert.Contains("Each Employee reports to one Employee, the Manager.", cut.Find("#overview-links").TextContent, StringComparison.Ordinal);

        cut.On(screen => screen.FindAll("#overview-things button")[1].Click());

        Assert.Equal(OntologySelection.OfThing("Designation"), _selection);
    }

    [Fact]
    public void Whole_LongLists_StartShortAndOpenOnRequest()
    {
        var cut = Show(NeuRail.TestKit.Ontology.BigOntology.Yaml(40, 50));
        Assert.Equal(30, cut.FindAll("#overview-things li").Count);

        cut.On("#overview-all-things", each => each.Click());
        cut.On("#overview-all-links", each => each.Click());

        Assert.Equal(40, cut.FindAll("#overview-things li").Count);
        Assert.Equal(50, cut.FindAll("#overview-links li").Count);
        Assert.Empty(cut.FindAll("#overview-all-things, #overview-all-links"));
    }

    [Fact]
    public async Task Dots_FollowTheTheme()
    {
        var cut = Show(OntologySamples.HrYaml);
        Assert.Contains(ThingColours.Fill(0, dark: false), cut.Find("#overview-things .dot").GetAttribute("style"), StringComparison.Ordinal);

        await Services.GetRequiredService<UserPreferencesState>().SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), Xunit.TestContext.Current.CancellationToken);

        cut.WaitForAssertion(() => Assert.Contains(ThingColours.Fill(0, dark: true), cut.Find("#overview-things .dot").GetAttribute("style"), StringComparison.Ordinal));
    }

    [Fact]
    public void Thing_ShowsItsDetailsTableAndLinksAsSentences()
    {
        var cut = Show(OntologySamples.HrYaml, OntologySelection.OfThing("Employee"));

        Assert.Equal("Employee", cut.Find("#panel-title").TextContent);
        Assert.Equal("One person we employ.", cut.Find("#thing-meaning").GetAttribute("value"));
        Assert.Contains("hr-db, Employees", cut.Find("#thing-home").TextContent, StringComparison.Ordinal);
        var rows = cut.FindAll("#thing-table tbody tr").Select(row => row.TextContent).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Contains("EmpID", rows[0], StringComparison.Ordinal);
        Assert.Contains("ID", rows[0], StringComparison.Ordinal);
        Assert.Contains("confidential", rows[3], StringComparison.Ordinal);
        Assert.Equal(2, cut.FindAll("#thing-links li").Count);
    }

    [Fact]
    public void Thing_MadeFromAColumn_SaysWhichValues()
    {
        var cut = Show(OntologySamples.HrYaml, OntologySelection.OfThing("Designation"));

        Assert.Contains("one per different value of Employees.Designation", cut.Find("#thing-home").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Link_ShowsItsSentenceAndMatch()
    {
        var link = OntologySelection.OfLink("Employee", "manager");
        var cut = Show(OntologySamples.HrYaml, link);

        Assert.Equal("Each Employee reports to one Employee, the Manager.", cut.Find("#link-sentence").TextContent);
        Assert.Equal("Employee's MgrID with the Manager's EmpID", cut.Find("#link-match-on").TextContent);
        Assert.Contains("100% matched when it was last measured", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);

        cut.Render(parameters => parameters.Add(panel => panel.Report, new OntologySampleReport([new OntologyLinkMatch("Employee", "manager", "Employee", 12, 11)], [])));

        Assert.Contains("92% match: 11 of 12 Employee rows find their Manager.", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Link_ToADraftThing_SaysWhatItWaitsFor()
    {
        var text = OntologySamples.HrYaml.Replace("neurail.values_of: Designation, neurail.status: confirmed", "neurail.values_of: Designation, neurail.status: draft", StringComparison.Ordinal);
        var cut = Show(text, OntologySelection.OfLink("Employee", "designation"));

        Assert.Equal("Chat ignores it while Designation is a draft.", cut.Find("#link-state").TextContent);
    }

    [Fact]
    public void Link_NeverMeasured_SaysSo()
    {
        var cut = Show(OntologySamples.HrYaml, OntologySelection.OfLink("Employee", "designation"));

        Assert.Contains("Not measured yet", cut.Find("#link-unmeasured").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Problems_AreTheSelectionsWithADotForOthers()
    {
        var cut = Show(OntologySamples.HrYaml.Replace("range: decimal", "range: decimel", StringComparison.Ordinal), OntologySelection.OfThing("Designation"));

        var tab = cut.FindAll(".mud-tab").Single(each => each.TextContent.Contains("Problems", StringComparison.Ordinal));
        Assert.Contains("Problems 0 •", tab.TextContent, StringComparison.Ordinal);
        cut.On(screen => screen.FindAll(".mud-tab").Single(each => each.TextContent.Contains("Problems", StringComparison.Ordinal)).Click());
        Assert.Contains("elsewhere", cut.Find("#panel-elsewhere").TextContent, StringComparison.Ordinal);

        Select(cut, OntologySelection.OfThing("Employee"));

        Assert.Contains("decimel", cut.Find("#panel-problems").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_MarksTheSelectionsLines()
    {
        var cut = Show(OntologySamples.HrYaml, OntologySelection.OfThing("Employee"));

        // The text is built, and brought to the lines, when its tab opens.
        Assert.Empty(cut.FindAll("#ontology-text"));
        _module.VerifyNotInvoke("reveal");
        OpenText(cut);
        cut.WaitForAssertion(() => _module.VerifyInvoke("reveal"));
        var marked = cut.FindAll(".gutter .chosen").Select(line => int.Parse(line.TextContent, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        var lines = OntologySamples.HrYaml.ReplaceLineEndings("\n").Split('\n');

        Assert.Equal("  Employee:", lines[marked[0] - 1]);
        Assert.StartsWith("    annotations:", lines[marked[^1] - 1], StringComparison.Ordinal);
    }

    [Fact]
    public void LineClicked_SelectsItsThingOrLink()
    {
        var cut = Show(OntologySamples.HrYaml);
        OpenText(cut);
        var lines = OntologySamples.HrYaml.ReplaceLineEndings("\n").Split('\n');

        cut.On(screen => screen.FindAll(".gutter .line")[Array.IndexOf(lines, "  manager:")].Click());
        Assert.Equal(OntologySelection.OfLink("Employee", "manager"), _selection);

        cut.On(screen => screen.FindAll(".gutter .line")[Array.IndexOf(lines, "  Designation:")].Click());
        Assert.Equal(OntologySelection.OfThing("Designation"), _selection);
    }

    [Fact]
    public void Back_ReturnsToThePreviousSelection()
    {
        var cut = Show(OntologySamples.HrYaml);
        Assert.True(cut.Find("#panel-back").HasAttribute("disabled"));
        Select(cut, OntologySelection.OfThing("Employee"));
        Select(cut, OntologySelection.OfLink("Employee", "manager"));

        cut.On("#panel-back", each => each.Click());
        Assert.Equal(OntologySelection.OfThing("Employee"), _selection);

        cut.On("#panel-back", each => each.Click());
        Assert.Equal(OntologySelection.Whole, _selection);
        Assert.True(cut.Find("#panel-back").HasAttribute("disabled"));
    }

    [Fact]
    public void IsA_Selected_OpensTheTextTab()
    {
        var text = OntologySamples.HrYaml.Replace("    description: A job title an employee can hold.\n", "    is_a: Employee\n", StringComparison.Ordinal);
        var cut = Show(text, OntologySelection.OfKind("Designation"));

        Assert.Contains("mud-tab-active", cut.FindAll(".mud-tab")[1].ClassList);
        Assert.Equal("Each Designation is a kind of Employee.", cut.Find("#kind-sentence").TextContent);
        Assert.Single(cut.FindAll(".gutter .chosen"));
    }

    [Fact]
    public void Unreadable_OpensTheTextAndListsTheProblem()
    {
        var cut = Show("classes: [");

        Assert.Contains("mud-tab-active", cut.FindAll(".mud-tab")[1].ClassList);
        cut.On(screen => screen.FindAll(".mud-tab")[2].Click());
        Assert.NotEmpty(cut.FindAll("#panel-problems li"));
    }

    [Fact]
    public void CheckOnData_ReportsWhatItFound()
    {
        Api.SampleReport = new OntologySampleReport([new OntologyLinkMatch("Employee", "manager", "Employee", 12, 11)], []);
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#overview-check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(11, _report?.Links[0].Matched));
        cut.WaitForAssertion(() => Assert.Contains("nothing to fix", cut.Find("#overview-checked").TextContent, StringComparison.Ordinal));
    }

    private static void OpenText(IRenderedComponent<OntologyPanel> cut) => cut.On(screen => screen.FindAll(".mud-tab")[1].Click());

    private static void Select(IRenderedComponent<OntologyPanel> cut, OntologySelection selection) =>
        cut.Render(parameters => parameters.Add(panel => panel.Selection, selection));

    private static OntologyDto Dto(string text, string? suggested = null, string? layers = null) =>
        new(Guid.NewGuid(), "Test", null, OntologyFormat.Yaml, text, suggested, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, null, 1) { Layers = layers };

    private IRenderedComponent<OntologyPanel> Show(string text, OntologySelection? selection = null, string? suggested = null, string? layers = null)
    {
        _model.Load(Dto(text, suggested, layers));
        _picture.Update(_model);
        IRenderedComponent<OntologyPanel>? cut = null;
        cut = Render<OntologyPanel>(parameters => parameters
            .Add(panel => panel.Model, _model)
            .Add(panel => panel.Picture, _picture)
            .Add(panel => panel.ReportHolds, true)
            .Add(panel => panel.Name, "Test")
            .Add(panel => panel.NameChanged, name => Task.FromResult(name.Length == 0 ? "Give it a name." : null))
            .Add(panel => panel.AddSource, () => _addSource++)
            .Add(panel => panel.Selection, selection ?? OntologySelection.Whole)
            .Add(panel => panel.SelectionChanged, chosen =>
            {
                _selection = chosen;
                Select(cut!, chosen);
            })
            .Add(panel => panel.Changed, chosen =>
            {
                _picture.Update(_model, _report);
                _selection = chosen ?? cut!.Instance.Selection;
                Select(cut!, _selection);
            })
            .Add(panel => panel.ReportChanged, report =>
            {
                _report = report;
                cut!.Render(again => again.Add(panel => panel.Report, report));
            }));
        return cut;
    }
}
