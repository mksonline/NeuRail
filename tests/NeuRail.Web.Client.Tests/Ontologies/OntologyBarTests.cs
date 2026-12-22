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
    private QuestionPreview? _preview;
    private IReadOnlyList<OntologyProposal> _proposals = [];

    [Fact]
    public void Typing_ASentence_ProposesAndApplies()
    {
        var cut = Show(OntologySamples.Map);

        cut.On("#map-command", each => each.Input("call cust_mstr Customer"));
        cut.On("#map-command", each => each.KeyDown("Enter"));
        cut.WaitForAssertion(() => Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal));
        cut.On(screen => screen.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Apply").Click());

        cut.WaitForAssertion(() => Assert.Contains("Customer", _model.Document!.Classes.Keys));
    }

    [Fact]
    public void Typing_UnknownSentenceWithoutHelper_SaysWhy()
    {
        var cut = Show(OntologySamples.Map);

        cut.On("#map-command", each => each.Input("make it pretty"));
        cut.On("#map-command", each => each.KeyDown("Enter"));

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

        cut.On("#map-command", each => each.Input("the customer master is really our customers"));
        cut.On("#map-command", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("#proposals li")));
        Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal);
        cut.On(screen => screen.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Reject").Click());
        // The button's handler is async, so the list can go after Click returns (the M17 flake pattern).
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#proposals")));

        Api.InterpretedLines = ["nothing useful"];
        cut.On("#map-command", each => each.Input("hmm"));
        cut.On("#map-command", each => each.KeyDown("Enter"));
        cut.WaitForAssertion(() => Assert.Contains("didn't find a change", cut.Find("#command-problem").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void TryAQuestion_TellsThePageWhatChatWouldUse()
    {
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#map-question", each => each.Input("who reports to Priya"));
        cut.WaitForAssertion(() => Assert.Equal(["Employee"], _preview?.Things));

        cut.On("#map-question", each => each.KeyDown("Escape"));

        cut.WaitForAssertion(() => Assert.Null(_preview));
        Assert.True(string.IsNullOrEmpty(cut.Find("#map-question").GetAttribute("value")));
    }

    [Fact]
    public async Task Proposals_AnsweredOnTheGraph_AreAppliedOrDropped()
    {
        var cut = Show(OntologySamples.Map);
        foreach (var sentence in new[] { "confirm Invoice", "make amount a thing" })
        {
            cut.On("#map-command", each => each.Input(sentence));
            cut.On("#map-command", each => each.KeyDown("Enter"));
        }

        cut.WaitForAssertion(() => Assert.Equal(2, _proposals.Count));

        var (confirm, make) = (_proposals[0].Id, _proposals[1].Id);

        // Answering twice reaches nobody else: the second answer isn't for the one that took its place.
        await cut.InvokeAsync(() => cut.Instance.AnswerAsync(confirm, yes: true));
        await cut.InvokeAsync(() => cut.Instance.AnswerAsync(confirm, yes: true));
        Assert.Equal([make], _proposals.Select(each => each.Id));
        await cut.InvokeAsync(() => cut.Instance.AnswerAsync(make, yes: false));

        Assert.Empty(_proposals);
        Assert.True(_model.Document!.Classes["Invoice"].IsConfirmed);
        Assert.Equal(2, _model.Document.Classes.Count);
    }

    private IRenderedComponent<OntologyBar> Show(string text, params string[] assistants)
    {
        Render<MudPopoverProvider>();
        _model.Load(new OntologyDto(Guid.NewGuid(), "Test", null, OntologyFormat.Yaml, text, null, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, null, 1));
        IRenderedComponent<OntologyBar>? cut = null;
        cut = Render<OntologyBar>(parameters => parameters
            .Add(bar => bar.Model, _model)
            .Add(bar => bar.Assistants, assistants)
            .Add(bar => bar.Previewed, preview => _preview = preview)
            .Add(bar => bar.Proposed, proposals => _proposals = proposals)
            .Add(bar => bar.HelperChanged, helper =>
            {
                _helper = helper;
                cut!.Render(again => again.Add(bar => bar.Helper, helper));
            }));
        return cut;
    }
}
