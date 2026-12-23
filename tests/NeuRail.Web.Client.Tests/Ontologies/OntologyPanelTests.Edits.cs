using AngleSharp.Dom;
using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <content>What the panel edits (M18.3), each checked on the document the text shows.</content>
public sealed partial class OntologyPanelTests
{
    private static readonly OntologySelection Employee = OntologySelection.OfThing("Employee");
    private static readonly OntologySelection Manager = OntologySelection.OfLink("Employee", "manager");

    private OntologyDocument Now => _model.Document!;

    [Fact]
    public void Rename_Enter_RenamesAndKeepsTheSelection()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);

        cut.On("#thing-name", each => each.Change("Person"));

        cut.WaitForAssertion(() => Assert.Equal("Person", cut.Find("#panel-title").TextContent));
        Assert.Equal(OntologySelection.OfThing("Person"), _selection);
        Assert.Equal("Person", Now.Slots["manager"].Range);
        Assert.Equal("Undo: Rename Employee to Person", _model.UndoLabel);
        // The same thing under another name is no step back.
        cut.On("#panel-back", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.Whole, _selection));
    }

    [Fact]
    public void Rename_TakenOrNotAName_SaysWhyAndChangesNothing()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);

        cut.On("#thing-name", each => each.Change("Designation"));
        cut.WaitForAssertion(() => Assert.Contains("Designation", cut.Find("#thing-name-problem").TextContent, StringComparison.Ordinal));
        cut.On("#thing-name", each => each.Change("   "));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.Find("#thing-name-problem").TextContent));

        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void Rename_Escape_TakesTheTypingBack()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);

        cut.On("#thing-name", each => each.Input("Per"));
        Assert.False(cut.Find("#thing-name").HasAttribute("data-settled"));
        cut.On("#thing-name", each => each.KeyDown("Escape"));

        Assert.Equal("Employee", cut.Find("#thing-name").GetAttribute("value"));
        Assert.True(cut.Find("#thing-name").HasAttribute("data-settled"));
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void Describe_AndAliases_WriteTheClass()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);

        cut.On("#thing-meaning", each => each.Change("Someone who works here."));
        cut.On("#thing-aliases", each => each.Change("staff,  colleague , staff"));

        cut.WaitForAssertion(() => Assert.Equal(["staff", "colleague"], Now.Classes["Employee"].Aliases));
        Assert.Equal("Someone who works here.", Now.Classes["Employee"].Description);
    }

    [Fact]
    public void ConfirmThing_MarksItConfirmed()
    {
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("Invoice"));
        Assert.Contains("A draft", cut.Find("#thing-state").TextContent, StringComparison.Ordinal);

        cut.On("#thing-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#thing-confirm")));
        Assert.True(Now.Classes["Invoice"].IsConfirmed);
    }

    [Fact]
    public void Details_AddRenameRemove()
    {
        var suggested = OntologySamples.HrYaml.Replace("salary, designation, manager]", "salary, designation, manager, hired]", StringComparison.Ordinal)
            .Replace("  designation_name:", "  hired: { range: date, annotations: { neurail.column: HiredOn } }\n  designation_name:", StringComparison.Ordinal);
        var cut = Show(OntologySamples.HrYaml, Employee, suggested);

        cut.On("#add-detail", each => each.Change("HiredOn"));
        cut.WaitForAssertion(() => Assert.Contains("HiredOn", cut.Find("#thing-table").TextContent, StringComparison.Ordinal));
        Assert.Equal("date", Now.SlotOf("Employee", "hired")!.Range);

        // It opens by itself, ready to be described.
        cut.On("#detail-name", each => each.Change("start_date"));
        cut.WaitForAssertion(() => Assert.Equal("start_date", cut.Find("#detail-name").GetAttribute("value")));
        Assert.Equal("HiredOn", Now.SlotOf("Employee", "start_date")!.Annotation(OntologyAnnotations.Column));

        cut.On("#detail-remove", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#detail-settings")));
        Assert.DoesNotContain("start_date", Now.SlotNamesOf("Employee"));
    }

    [Fact]
    public void Detail_KindRequiredUsableAndRules_WriteTheSlot()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);
        cut.On("#detail-last_name", each => each.Click());

        cut.On("#detail-kind", each => each.Change("date"));
        cut.On("#detail-required", each => each.Change(true));
        cut.On("#detail-usable", each => each.Change(false));
        cut.On("#detail-aliases", each => each.Change("surname"));
        cut.On("#detail-pattern", each => each.Change("^[A-Z]"));
        cut.WaitForAssertion(() => Assert.Equal("^[A-Z]", Now.SlotOf("Employee", "last_name")!.Pattern));

        var slot = Now.SlotOf("Employee", "last_name")!;
        Assert.Equal(("date", true, "draft", "surname"), (slot.Range, slot.Required, slot.Annotation(OntologyAnnotations.Status), slot.Aliases[0]));
        Assert.Contains("More rules •", cut.Find("#detail-rules summary").TextContent, StringComparison.Ordinal);
        Assert.Contains("required", cut.Find("tr.chosen").TextContent, StringComparison.Ordinal);

        cut.On("#detail-values", each => each.Change("Shah, Lee"));
        cut.WaitForAssertion(() => Assert.Equal(["Shah", "Lee"], Now.Enums["last_name_values"].PermissibleValues.Keys));
        // A detail with its own list of values has no other kind to pick.
        Assert.Empty(cut.FindAll("#detail-kind"));
    }

    [Fact]
    public void Detail_MarkedTheId_MovesIt()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);
        cut.On("#detail-last_name", each => each.Click());

        cut.On("#detail-id", each => each.Change(true));

        cut.WaitForAssertion(() => Assert.True(Now.SlotOf("Employee", "last_name")!.Identifier));
        Assert.NotEqual(true, Now.SlotOf("Employee", "emp_id")!.Identifier);
        Assert.Null(Now.SlotOf("Employee", "manager")!.Annotation(OntologyAnnotations.Match));
    }

    [Fact]
    public void Detail_ConfidentialLowered_AsksWhy()
    {
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("CustMstr"));
        cut.On("#detail-email", each => each.Click());

        cut.On("#detail-confidential", each => each.Change(false));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#lower-confirm").HasAttribute("disabled")));
        // Until there is a reason it stays confidential, and the box says so.
        Assert.True(cut.Find("#detail-confidential").HasAttribute("checked"));
        cut.On("#lower-reason", each => each.Input("Only test data"));
        cut.On("#lower-reason", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#detail-lower")));
        var email = Now.SlotOf("CustMstr", "email")!;
        Assert.Equal("internal", email.Annotation(OntologyAnnotations.Sensitivity));
        Assert.Equal("Only test data", email.Annotations[OntologyAnnotations.SensitivityOverride].Entries["reason"].Text);
        Assert.Equal("Undo: Lower CustMstr's email to Internal", _model.UndoLabel);
    }

    [Fact]
    public void Detail_ConfidentialEscapeCancelsAndTheButtonLowers()
    {
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("CustMstr"));
        cut.On("#detail-email", each => each.Click());

        cut.On("#detail-confidential", each => each.Change(false));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#lower-reason")));
        cut.On("#lower-reason", each => each.KeyDown("Escape"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#lower-reason")));
        Assert.False(_model.CanUndo);

        cut.On("#detail-confidential", each => each.Change(false));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#lower-reason")));
        cut.On("#lower-reason", each => each.Input("Masked upstream"));
        cut.On("#lower-confirm", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Masked upstream", _model.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void Detail_MakeThisAThing_AddsItAndSelectsIt()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);
        cut.On("#detail-last_name", each => each.Click());

        cut.On("#detail-thing", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.OfThing("LastName"), _selection));
        Assert.Equal("LastName", Now.Classes["LastName"].Annotation(OntologyAnnotations.ValuesOf));
        Assert.Contains("one per different value of Employees.LastName", cut.Find("#thing-home").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Colour_Picked_IsAPlaceStep()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);

        cut.On("#colour-5", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find("#colour-5").GetAttribute("aria-pressed")));
        Assert.Equal(5, _model.Layout.Things["Employee"].Colour);
        Assert.False(_model.IsDirty);
        Assert.True(_model.CanUndo);
    }

    [Fact]
    public void Blank_TiedToATable_GetsItsHome()
    {
        var (document, _) = OntologyMapEdits.AddBlankThing(OntologySerializer.Read(OntologySamples.HrYaml).Document!, "Department");
        var suggested = OntologySamples.HrYaml + "\n";
        suggested = suggested.Replace("slots:\n  emp_id:", "  Dept:\n    slots: [emp_id]\n    annotations: { neurail.source: hr-db, neurail.table: Departments, neurail.status: draft }\nslots:\n  emp_id:", StringComparison.Ordinal);
        var cut = Show(OntologySerializer.Write(document, OntologyFormat.Yaml), OntologySelection.OfThing("Department"), suggested);
        Assert.Empty(cut.FindAll("#thing-peek"));

        cut.On("#thing-tie", each => each.Change("Dept"));

        cut.WaitForAssertion(() => Assert.Contains("hr-db, Departments", cut.Find("#thing-home").TextContent, StringComparison.Ordinal));
        Assert.Equal("Departments", Now.Classes["Department"].Annotation(OntologyAnnotations.Table));
    }

    [Fact]
    public void Wording_Typed_ChangesTheSentenceAndTheTitle()
    {
        var cut = Show(OntologySamples.HrYaml, Manager);

        cut.On("#link-wording", each => each.Input("answers to"));
        Assert.Equal("Each Employee answers to one Employee, the Manager.", cut.Find("#link-sentence").TextContent);
        Assert.Equal("reports to", Now.Slots["manager"].Title);

        cut.On("#link-wording", each => each.Change("answers to"));
        cut.WaitForAssertion(() => Assert.Equal("answers to", Now.Slots["manager"].Title));

        // Without words of its own it gets NeuRail's, and the document holds none.
        cut.On("#link-wording", each => each.Change(string.Empty));
        cut.WaitForAssertion(() => Assert.Null(Now.Slots["manager"].Title));
    }

    [Fact]
    public void Link_JustDrawn_TakesTheCaret()
    {
        var cut = Show(OntologySamples.HrYaml);
        cut.Render(parameters => parameters.Add(panel => panel.New, Manager).Add(panel => panel.Selection, Manager));

        cut.WaitForAssertion(() => Assert.Single(JSInterop.VerifyFocusAsyncInvoke().Arguments, argument => argument is Microsoft.AspNetCore.Components.ElementReference));
    }

    [Fact]
    public void FarEnd_Renamed_RenamesTheSlot()
    {
        var cut = Show(OntologySamples.HrYaml, Manager);

        cut.On("#link-role", each => each.Change("Team Lead"));

        cut.WaitForAssertion(() => Assert.Equal("Each Employee reports to one Employee, the Team lead.", cut.Find("#link-sentence").TextContent));
        Assert.DoesNotContain("manager", Now.SlotNamesOf("Employee"));
        Assert.Equal(_selection.Link, Now.SlotNamesOf("Employee")[^1]);
        Assert.Equal("MgrID", Now.SlotOf("Employee", _selection.Link!)!.Annotation(OntologyAnnotations.Column));
    }

    [Fact]
    public void HowMany_AndMustHaveOne_WriteTheSlot()
    {
        var cut = Show(OntologySamples.HrYaml, Manager);

        cut.On("#link-many", each => each.Change("many"));
        cut.On("#link-required", each => each.Change(true));
        cut.On("#link-aliases", each => each.Change("boss"));

        cut.WaitForAssertion(() => Assert.Equal(["boss"], Now.Slots["manager"].Aliases));
        Assert.Equal((true, true), (Now.Slots["manager"].Multivalued, Now.Slots["manager"].Required));
        Assert.Contains("many", cut.Find("#link-sentence").TextContent, StringComparison.Ordinal);
        cut.On("#link-many", each => each.Change("one"));
        cut.WaitForAssertion(() => Assert.Null(Now.Slots["manager"].Multivalued));
    }

    [Fact]
    public void MatchedOn_Changed_ClearsTheMatch()
    {
        var cut = Show(OntologySamples.HrYaml, Manager);
        Assert.Contains("100%", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);

        cut.On("#link-match", each => each.Change("last_name"));

        cut.WaitForAssertion(() => Assert.Contains("LastName", cut.Find("#link-match-on").TextContent, StringComparison.Ordinal));
        Assert.Null(Now.Slots["manager"].Annotation(OntologyAnnotations.Match));
        Assert.DoesNotContain("last_name", Now.SlotNamesOf("Employee"));
        Assert.NotNull(cut.Find("#link-unmeasured"));
    }

    [Fact]
    public void Swap_TurnsItRound()
    {
        var cut = Show(Linked(), OntologySelection.OfLink("Invoice", "custmstr"));

        cut.On("#link-swap", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("CustMstr", _selection.Thing));
        Assert.Equal("Invoice", Now.SlotOf("CustMstr", _selection.Link!)!.Range);
        // Nothing points from one thing to itself the other way round.
        Assert.Empty(Show(OntologySamples.HrYaml, Manager).FindAll("#link-swap"));
    }

    [Fact]
    public void Confirm_TargetWithoutAnId_IsOffAndOffersTheFix()
    {
        var withoutId = OntologySerializer.Write(OntologyMapEdits.SetIdentifier(OntologySerializer.Read(Linked()).Document!, "CustMstr", null), OntologyFormat.Yaml);
        var cut = Show(withoutId, OntologySelection.OfLink("Invoice", "custmstr"));
        Assert.True(cut.Find("#link-confirm").HasAttribute("disabled"));
        Assert.Contains("ID", cut.Find("#link-why-not").TextContent, StringComparison.Ordinal);

        cut.On("#link-pick-id", each => each.Change("id"));

        cut.WaitForAssertion(() => Assert.False(cut.Find("#link-confirm").HasAttribute("disabled")));
        cut.On("#link-confirm", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-confirm")));
        Assert.Equal("confirmed", Now.Slots["custmstr"].Annotation(OntologyAnnotations.Status));
    }

    [Fact]
    public void CheckOnData_ShowsTheMatchAndKeepsIt()
    {
        Api.SampleReport = new OntologySampleReport(
            [new OntologyLinkMatch("Invoice", "custmstr", "CustMstr", 100, 97, [new("custmstr", "4"), new("email", OntologyPeekCell.Mask, Sensitivity.Confidential)]) { Empty = 1 }], []);
        var cut = Show(Linked(), OntologySelection.OfLink("Invoice", "custmstr"));

        cut.On("#link-check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("97% match: 97 of 100 Invoice rows find their CustMstr. 1 has no value.", cut.Find("#link-measure").TextContent, StringComparison.Ordinal));
        Assert.Contains("email ••••", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);
        cut.WaitForAssertion(() => Assert.Equal("0.97", Now.Slots["custmstr"].Annotation(OntologyAnnotations.Match)));
        Assert.Equal("Confirm with 97% match", cut.Find("#link-confirm").TextContent.Trim());
    }

    [Fact]
    public void CheckOnData_NoValuesToCompare_SaysSoAndKeepsADraft()
    {
        Api.SampleReport = new OntologySampleReport([], [ValidationIssue.Warning(IssueCodes.OntologySampleUnreadable, "invoices couldn't be read.", "Check it.").AtPath("classes.Invoice")]);
        var cut = Show(Linked(), OntologySelection.OfLink("Invoice", "custmstr"));

        cut.On("#link-check", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("invoices couldn't be read.", cut.Find("#link-unmeasured").TextContent, StringComparison.Ordinal));
        Api.SampleReport = new OntologySampleReport([], []);
        cut.On("#link-check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("found no values", cut.Find("#link-unmeasured").TextContent, StringComparison.Ordinal));
        Assert.Equal("draft", Now.Slots["custmstr"].Annotation(OntologyAnnotations.Status));
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void CheckOnData_ListsWhatItFoundWithWhy()
    {
        Api.SampleReport = new OntologySampleReport([], [ValidationIssue.Warning(IssueCodes.OntologySampleRuleBroken, "amount is empty in 10% of rows.", "Fill it.").AtPath("classes.Invoice")]);
        var cut = Show(OntologySamples.Map);

        cut.On("#overview-check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("amount is empty in 10% of rows.", cut.Find("#overview-found").TextContent, StringComparison.Ordinal));
        cut.Render(parameters => parameters.Add(panel => panel.ReportHolds, false));
        Assert.Contains("changed since", cut.Find("#overview-checked").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#overview-found"));
    }

    [Fact]
    public void TurnBack_MakesItAPlainDetail()
    {
        var cut = Show(Linked(), OntologySelection.OfLink("Invoice", "custmstr"));

        cut.On("#link-back", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.OfThing("Invoice"), _selection));
        Assert.Empty(OntologyMapEdits.Links(Now));
        Assert.Null(Now.Slots["custmstr"].Range);
    }

    [Fact]
    public void Link_Removed_IsGoneWithUndo()
    {
        var cut = Show(OntologySamples.HrYaml, Manager);

        cut.On("#link-remove", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(Employee, _selection));
        Assert.DoesNotContain("manager", Now.SlotNamesOf("Employee"));
        _model.Undo();
        Assert.Contains("manager", Now.SlotNamesOf("Employee"));
    }

    [Fact]
    public void ConfirmAllDrafts_ConfirmsWhatCanBeConfirmed()
    {
        var cut = Show(Linked());

        cut.On("#overview-confirm-all", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Chat understands 2 of 2 things", cut.Find("#overview-coverage").TextContent));
        Assert.True(Assert.Single(OntologyMapEdits.Links(Now)).Confirmed);
        Assert.Empty(cut.FindAll("#overview-confirm-all"));
        _model.Undo();
        Assert.False(_model.CanUndo);
    }

    [Fact]
    public void AddASource_AsksThePage()
    {
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#overview-add-source", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(1, _addSource));
    }

    [Fact]
    public void Name_Refused_SaysWhy()
    {
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#ontology-name", each => each.Change(string.Empty));

        cut.WaitForAssertion(() => Assert.Equal("Give it a name.", cut.Find("#ontology-name-problem").TextContent));
    }

    [Fact]
    public void ResetEverything_AsksAboutAddedLinks()
    {
        var dialogs = Render<MudBlazor.MudDialogProvider>();
        var cut = Show(Linked(), suggested: OntologySamples.Map);

        cut.On("#overview-reset", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("Reset everything?", dialogs.Markup, StringComparison.Ordinal));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").Click());
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("button")));
        Assert.False(_model.CanUndo);

        cut.On("#overview-reset", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotEmpty(dialogs.FindAll("button")));
        dialogs.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == "Reset my links too").Click());

        cut.WaitForAssertion(() => Assert.True(_model.CanUndo));
        Assert.Empty(OntologyMapEdits.Links(Now));
    }

    [Fact]
    public void Removed_SinceSaved_IsListedWithUndo()
    {
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("Invoice"));
        cut.On("#thing-remove", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Invoice", cut.Find("#overview-removed").TextContent, StringComparison.Ordinal));

        cut.On("#bring-back-Invoice", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.OfThing("Invoice"), _selection));
        Assert.True(Now.Equals(_model.SavedDocument));
    }

    [Fact]
    public void Changes_SinceTheGuess_AreTheSelectionsWithReset()
    {
        var cut = Show(OntologySamples.Billing, OntologySelection.OfThing("Customer"), OntologySamples.Suggested);
        OpenText(cut);

        cut.On("#show-changes", each => each.Change(true));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("#changes > li")));
        Assert.Empty(cut.FindAll("#ontology-text"));
        cut.On("#reset-Customer", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Customer is as NeuRail guessed it.", cut.Find("#no-changes").TextContent, StringComparison.Ordinal));
        Assert.Equal("thing Customer", _model.LastReset);
    }

    [Fact]
    public void Peek_ShowsRowsMaskedAndClosesAgain()
    {
        Api.Peeks["CustMstr"] = new OntologyPeek("CustMstr", [[new("name", "Acme"), new("email", OntologyPeekCell.Mask, Sensitivity.Confidential)]]);
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("CustMstr"));

        cut.On("#thing-peek", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Acme", cut.Find("#thing-rows").TextContent, StringComparison.Ordinal));
        Assert.Equal(OntologyPeekCell.Mask, cut.Find("#thing-rows td.masked").TextContent);

        cut.On("#thing-peek", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#thing-rows")));
    }

    [Fact]
    public void Peek_NoRowsOrTheServersReason_IsShown()
    {
        Api.Peeks["Invoice"] = new OntologyPeek("Invoice", []);
        var cut = Show(OntologySamples.Map, OntologySelection.OfThing("Invoice"));
        cut.On("#thing-peek", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("no rows", cut.Find("#thing-rows").TextContent, StringComparison.Ordinal));

        Select(cut, OntologySelection.OfThing("CustMstr"));
        cut.On("#thing-peek", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.Find("#thing-peek-problem").TextContent));
    }

    [Fact]
    public void Broken_Text_SwitchesTheEditingOff()
    {
        var cut = Show(OntologySamples.HrYaml, Employee);
        _model.Edit("classes: [");
        _picture.Update(_model);

        cut.Render();

        Assert.All(cut.FindAll("#thing-details input"), field => Assert.True(field.HasAttribute("disabled")));
    }

    private static string Linked()
    {
        var (document, _) = OntologyMapEdits.AddLink(OntologySerializer.Read(OntologySamples.Map).Document!, "Invoice", "CustMstr", LinkCardinality.One, "customer_id");
        return OntologySerializer.Write(document, OntologyFormat.Yaml);
    }
}
