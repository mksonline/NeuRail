using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <content>What the graph edits by itself (M18.3).</content>
public sealed partial class OntologyGraphViewTests
{
    private OntologyDocument Now => _model.Document!;

    [Fact]
    public async Task AddThing_Blank_AddsADraftCircleReadyToName()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.BackgroundDoubleClicked(610, 130, 300, 200));
        cut.WaitForAssertion(() => Assert.Contains("left:300px;top:200px", cut.Find("#add-thing-menu").GetAttribute("style"), StringComparison.Ordinal));
        cut.On("#add-blank", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Thing", cut.Find("#graph-rename").GetAttribute("value")));
        Assert.False(Now.Classes["Thing"].IsConfirmed);
        Assert.Equal((600d, 120d), (_layout!.Things["Thing"].X, _layout.Things["Thing"].Y));
        cut.WaitForAssertion(() => _canvas.VerifyInvoke("select"));

        cut.On("#graph-rename", each => each.Input("Department"));
        cut.On("#graph-rename", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.Contains("Department", Now.Classes.Keys));
        Assert.Equal(OntologySelection.OfThing("Department"), _selection);
        cut.WaitForAssertion(() => Assert.Equal("Department", _canvas.VerifyInvoke("focusNode").Arguments[0]));
        Assert.Equal(600, _model.Layout.Things["Department"].X);
    }

    [Fact]
    public void AddThing_FromTheButton_GoesToTheMiddleOfTheView()
    {
        _canvas.Setup<CanvasPoint?>("centre").SetResult(new CanvasPoint(1000, 500));
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#graph-add", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#add-blank")));
        cut.On("#add-blank", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Thing", Now.Classes.Keys));
        Assert.Equal((1008d, 504d), (_layout!.Things["Thing"].X, _layout.Things["Thing"].Y));
    }

    [Fact]
    public void AddThing_MenuEscapeClosesAndSourceAsksThePage()
    {
        var cut = Show(OntologySamples.HrYaml);
        cut.On("#graph-add", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find("#graph-add").GetAttribute("aria-expanded")));
        cut.On("#add-thing-menu", each => each.KeyDown("Escape"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#add-thing-menu")));

        cut.On("#graph-add", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#add-source")));
        cut.On("#add-source", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(1, _addSource));
    }

    [Fact]
    public void AddThing_FromATable_ListsWhatNeuRailFoundBySource()
    {
        var dialogs = RenderHosts();
        var suggested = OntologySamples.Map.Replace(
            "slots:\n  id:", "  Payment:\n    slots: [amount]\n    annotations:\n      neurail.source: Sales\n      neurail.table: payments\n      neurail.status: draft\nslots:\n  id:", StringComparison.Ordinal);
        var cut = Show(OntologySamples.Map, suggested: suggested);
        Assert.Equal("+1 more", cut.Find(".more").TextContent);

        cut.On(".more", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("payments", dialogs.Find("fieldset").TextContent, StringComparison.Ordinal));
        Assert.Equal("Sales", dialogs.Find("legend").TextContent);
        Assert.True(dialogs.Find("#add-confirm").HasAttribute("disabled"));
        dialogs.On("#add-filter", each => each.Input("zebra"));
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("fieldset")));
        dialogs.On("#add-filter", each => each.Input("pay"));
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindAll("fieldset")));
        dialogs.On("#add-Payment", each => each.Change(true));
        dialogs.On("#add-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Payment']")));
        Assert.Equal(OntologySelection.OfThing("Payment"), _selection);
        Assert.Empty(cut.FindAll(".more"));
        Assert.Equal("Undo: Add Payment", _model.UndoLabel);
    }

    [Fact]
    public void AddThing_FromATable_NothingRead_OffersASource()
    {
        var dialogs = RenderHosts();
        var cut = Show(OntologySamples.Map);
        cut.On("#graph-add", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#add-table")));
        cut.On("#add-table", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("hasn't read a source yet", dialogs.Find("#add-none").TextContent, StringComparison.Ordinal));
        dialogs.On("#add-dialog-source", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(1, _addSource));
    }

    [Fact]
    public void AddThing_FromAColumn_MakesTheThingAndItsLink()
    {
        var dialogs = RenderHosts();
        var cut = Show(OntologySamples.HrYaml);
        cut.On("#graph-add", each => each.Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#add-column")));
        cut.On("#add-column", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#column-pick")));
        // Not the ID, and not what is a link already.
        Assert.Equal(["Employee.first_name", "Employee.last_name", "Employee.salary"], dialogs.FindAll("optgroup option").Select(option => option.GetAttribute("value")));

        dialogs.On("#column-pick", each => each.Change("Employee.salary"));
        dialogs.WaitForAssertion(() => Assert.Contains("can't tell these things apart", dialogs.Find("#column-confidential").TextContent, StringComparison.Ordinal));
        dialogs.On("#column-pick", each => each.Change("Employee.last_name"));
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#column-confidential")));
        dialogs.On("#column-name", each => each.Input("Family"));
        dialogs.On("#column-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Family']")));
        Assert.Equal("LastName", Now.Classes["Family"].Annotation(OntologyAnnotations.ValuesOf));
        Assert.Contains(OntologyMapEdits.Links(Now), link => link.Thing == "Employee" && link.Target == "Family" && link.Confirmed);
    }

    [Fact]
    public async Task LinkDrawn_OntoAnotherCircle_AddsADraftLinkSelected()
    {
        var cut = Show(OntologySamples.Map);

        await cut.InvokeAsync(() => cut.Instance.LinkDrawn("Invoice", "CustMstr"));

        var link = Assert.Single(OntologyMapEdits.Links(Now));
        Assert.Equal(("Invoice", "CustMstr", false), (link.Thing, link.Target, link.Confirmed));
        Assert.Equal("customer_id", OntologyMapEdits.MatchColumn(Now, "Invoice", link.Name));
        Assert.Equal(OntologySelection.OfLink("Invoice", link.Name), _selection);
        Assert.Equal(_selection, _drawn);
        Assert.Contains("just-added", cut.Find("[data-chip] .chip").ClassList);
    }

    [Fact]
    public async Task LinkDrawn_OntoItself_AddsALoop()
    {
        var cut = Show(OntologySamples.HrYaml.Replace("designation, manager]", "designation]", StringComparison.Ordinal));

        await cut.InvokeAsync(() => cut.Instance.LinkDrawn("Employee", "Employee"));

        var loop = Assert.Single(OntologyMapEdits.Links(Now), link => link.Thing == link.Target);
        Assert.False(loop.Confirmed);
        Assert.Contains(cut.FindAll("g[data-link]"), edge => edge.GetAttribute("data-from") == edge.GetAttribute("data-to"));
    }

    [Fact]
    public async Task LinkDrawn_ValueOnTheOtherSide_TurnsItRoundAndSaysSo()
    {
        var snackbars = Render<MudBlazor.MudSnackbarProvider>();
        var cut = Show(OntologySamples.Map);

        await cut.InvokeAsync(() => cut.Instance.LinkDrawn("CustMstr", "Invoice"));

        Assert.Equal(("Invoice", "CustMstr"), (OntologyMapEdits.Links(Now)[0].Thing, OntologyMapEdits.Links(Now)[0].Target));
        snackbars.WaitForAssertion(() => Assert.Contains("Drawn the other way round: Invoice holds the value", snackbars.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task LinkDrawn_WithoutATarget_DoesNothing()
    {
        var cut = Show(OntologySamples.Map);

        await cut.InvokeAsync(() => cut.Instance.LinkDrawn("Invoice", "Gone"));
        await cut.InvokeAsync(() => cut.Instance.LinkDrawn("Gone", "Invoice"));

        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void Draft_TickAndCross_ConfirmAndTurnBack()
    {
        var (document, link) = OntologyMapEdits.AddLink(OntologySerializer.Read(OntologySamples.Map).Document!, "Invoice", "CustMstr", LinkCardinality.One, "customer_id");
        var cut = Show(OntologySerializer.Write(document, OntologyFormat.Yaml));
        Assert.Equal(2, cut.FindAll(".tick").Count);

        cut.On(".tick[data-near='Invoice']", each => each.Click());
        cut.WaitForAssertion(() => Assert.True(Now.Classes["Invoice"].IsConfirmed));
        Assert.Contains("just-confirmed", cut.Find("[data-node='Invoice']").ClassList);

        cut.On(".verdict .yes", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("confirmed", Now.Slots[link].Annotation(OntologyAnnotations.Status)));
        Assert.Empty(cut.FindAll(".verdict"));

        _model.Undo();
        _picture.Update(_model);
        cut.Render();
        cut.On(".verdict .no", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(OntologyMapEdits.Links(Now)));
    }

    [Fact]
    public void Draft_TickThatCantConfirm_SelectsItAndSaysWhy()
    {
        var snackbars = Render<MudBlazor.MudSnackbarProvider>();
        var (document, link) = OntologyMapEdits.AddLink(OntologySerializer.Read(OntologySamples.Map).Document!, "Invoice", "CustMstr", LinkCardinality.One, "customer_id");
        var text = OntologySerializer.Write(OntologyMapEdits.MatchOn(document, "Invoice", link, null), OntologyFormat.Yaml);
        var cut = Show(text);

        cut.On(".verdict .yes", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.OfLink("Invoice", link), _selection));
        snackbars.WaitForAssertion(() => Assert.Contains("can't be confirmed yet", snackbars.Markup, StringComparison.Ordinal));
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public async Task Delete_RemovesTheSelectionWithUndo()
    {
        var snackbars = Render<MudBlazor.MudSnackbarProvider>();
        var cut = Show(OntologySamples.Map);
        await cut.InvokeAsync(() => cut.Instance.NodeClicked("Invoice"));

        await cut.InvokeAsync(() => cut.Instance.DeletePressed(null, null));

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-node='Invoice']")));
        Assert.Equal(OntologySelection.Whole, _selection);
        snackbars.WaitForAssertion(() => Assert.Contains("Removed Invoice", snackbars.Markup, StringComparison.Ordinal));
        snackbars.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Undo").Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Invoice']")));
    }

    [Fact]
    public async Task Delete_AThingOthersNeed_AsksFirst()
    {
        var dialogs = RenderHosts();
        var cut = Show(OntologySamples.HrYaml);

        var removing = cut.InvokeAsync(() => cut.Instance.DeletePressed("Employee", null));
        dialogs.WaitForAssertion(() => Assert.Contains("Designation is made from its columns and goes with it.", dialogs.Markup, StringComparison.Ordinal));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Keep it").Click());
        await removing;
        Assert.False(_model.CanUndo);

        removing = cut.InvokeAsync(() => cut.Instance.DeletePressed("Employee", null));
        dialogs.WaitForAssertion(() => Assert.NotEmpty(dialogs.FindAll("button")));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Remove").Click());
        await removing;
        Assert.Empty(Now.Classes);
    }

    [Fact]
    public async Task Delete_AThingADraftLinkPointsAt_SaysTheLinkGoesToo()
    {
        var dialogs = RenderHosts();
        var (blank, thing) = OntologyMapEdits.AddBlankThing(OntologySerializer.Read(OntologySamples.HrYaml).Document!);
        var (document, link) = OntologyMapEdits.AddLink(blank, "Employee", thing, LinkCardinality.One, null);
        var cut = Show(OntologySerializer.Write(document, OntologyFormat.Yaml));

        var removing = cut.InvokeAsync(() => cut.Instance.DeletePressed(thing, null));
        dialogs.WaitForAssertion(() => Assert.Contains("1 link to it is matched on nothing and goes with it.", dialogs.Markup, StringComparison.Ordinal));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Remove").Click());
        await removing;

        Assert.DoesNotContain(link, Now.Classes["Employee"].Slots);
    }

    [Fact]
    public async Task Delete_WithNothingSelected_DoesNothing()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.DeletePressed(null, null));

        Assert.False(_model.CanUndo);
    }

    [Fact]
    public async Task Rename_InPlace_EnterSavesEscapeCancels()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.NodeDoubleClicked("Employee"));
        cut.On("#graph-rename", each => each.Input("Person"));
        cut.On("#graph-rename", each => each.KeyDown("Escape"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#graph-rename")));
        Assert.False(_model.CanUndo);

        await cut.InvokeAsync(() => cut.Instance.NodeDoubleClicked("Employee"));
        cut.On("#graph-rename", each => each.Input("Person"));
        cut.On("#graph-rename", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Person']")));
        Assert.Empty(cut.FindAll("#graph-rename"));
        Assert.Equal(OntologySelection.OfThing("Person"), _selection);
    }

    [Fact]
    public void TidyUp_IsOneStep()
    {
        var cut = Show(OntologySamples.HrYaml);
        var before = _model.Layout;
        _model.Place(before.With("Employee", before.Things["Employee"] with { X = 2400, Y = 1200 }), "Move Employee");
        _picture.Update(_model);

        cut.On("#graph-tidy", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Undo: Tidy up", _model.UndoLabel));
        Assert.NotEqual(2400, _model.Layout.Things["Employee"].X);
        cut.WaitForAssertion(() => _canvas.VerifyInvoke("fit"));
        _model.Undo();
        Assert.Equal(2400, _model.Layout.Things["Employee"].X);
        Assert.False(_model.IsDirty);
    }

    [Fact]
    public void ChangedSinceSaved_MarksTheCircleAndTheChip()
    {
        var cut = Show(OntologySamples.HrYaml);
        Assert.Empty(cut.FindAll(".mark"));

        _model.Apply(document => OntologyMapEdits.Describe(document, "Designation", "A job."), "Describe");
        _model.Apply(document => OntologyMapEdits.SetSlot(document, "Employee", "manager", slot => slot with { Title = "answers to" }), "Word");
        _model.Apply(document => OntologyMapEdits.AddBlankThing(document, "Team").Document, "Add");
        _picture.Update(_model);
        cut.Render();

        Assert.Equal("~", cut.Find("[data-node='Designation'] .mark").TextContent);
        Assert.Equal("+", cut.Find("[data-node='Team'] .mark").TextContent);
        Assert.Single(cut.FindAll("[data-chip] .mark"));
        Assert.Contains("added", cut.Find("[data-node='Team']").GetAttribute("aria-label"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CheckedOnData_ThingMadeFromAColumn_SaysItsCountOfValues()
    {
        var cut = Show(OntologySamples.HrYaml);
        _report = new OntologySampleReport([], []) { Values = [new OntologyValueCount("Designation", "Designation", 4, false)] };

        _picture.Update(_model, _report);
        cut.Render();

        Assert.Contains("4 values", cut.Find("[data-node='Designation']").TextContent, StringComparison.Ordinal);
    }
}
