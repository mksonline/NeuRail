using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The bar under the graph: edit by typing, with or without a helper model, and Try a question.</summary>
public sealed class OntologyBarTests : ClientTestContext
{
    private readonly OntologyEditorModel _model = new();
    private string? _helper;

    [Fact]
    public void Typing_ASentence_ProposesAndApplies()
    {
        var cut = Show(OntologySamples.Map);

        cut.Find("#map-command").Input("call cust_mstr Customer");
        cut.Find("#map-command").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal));
        cut.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Apply").Click();

        cut.WaitForAssertion(() => Assert.Contains("Customer", _model.Document!.Classes.Keys));
    }

    [Fact]
    public void Typing_UnknownSentenceWithoutHelper_SaysWhy()
    {
        var cut = Show(OntologySamples.Map);

        cut.Find("#map-command").Input("make it pretty");
        cut.Find("#map-command").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Contains("didn't understand", cut.Find("#command-problem").TextContent, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll("#map-helper"));
    }

    [Fact]
    public async Task Typing_WithAHelperModel_ProposesWhatTheGrammarReadsInItsLines()
    {
        Api.InterpretedLines = ["call cust_mstr Customer", "drop everything"];
        var cut = Show(OntologySamples.Map, "Helper");
        var select = cut.FindComponent<MudSelect<string>>();
        await cut.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync("Helper"));
        Assert.Equal("Helper", _helper);

        cut.Find("#map-command").Input("the customer master is really our customers");
        cut.Find("#map-command").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("#proposals li")));
        Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal);
        cut.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Reject").Click();
        // The button's handler is async, so the list can go after Click returns (the M17 flake pattern).
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#proposals")));

        Api.InterpretedLines = ["nothing useful"];
        cut.Find("#map-command").Input("hmm");
        cut.Find("#map-command").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.Contains("didn't find a change", cut.Find("#command-problem").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void TryAQuestion_PreviewsTheThingsAndSource()
    {
        var cut = Show(OntologySamples.Map);

        cut.Find("#map-question").Input("total invoices per customer");

        cut.WaitForAssertion(() => Assert.Contains("Would ask Sales about", cut.Find("#question-preview").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void TryAQuestion_ConfirmedThings_ExplainShowsTheReads()
    {
        var cut = Show(OntologySamples.Map.Replace("neurail.status: draft", "neurail.status: confirmed", StringComparison.Ordinal));

        cut.Find("#map-question").Input("total invoices per customer");

        cut.WaitForAssertion(() => Assert.Contains(
            "Sales: SELECT id, customer_id, amount FROM invoices (at most 200 rows, confirmed details only)", cut.Find("#question-explain").TextContent, StringComparison.Ordinal));
    }

    private IRenderedComponent<OntologyBar> Show(string text, params string[] assistants)
    {
        Render<MudPopoverProvider>();
        _model.Load(new OntologyDto(Guid.NewGuid(), "Test", null, OntologyFormat.Yaml, text, null, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, null, 1));
        IRenderedComponent<OntologyBar>? cut = null;
        cut = Render<OntologyBar>(parameters => parameters
            .Add(bar => bar.Model, _model)
            .Add(bar => bar.Assistants, assistants)
            .Add(bar => bar.HelperChanged, helper =>
            {
                _helper = helper;
                cut!.Render(again => again.Add(bar => bar.Helper, helper));
            }));
        return cut;
    }
}
