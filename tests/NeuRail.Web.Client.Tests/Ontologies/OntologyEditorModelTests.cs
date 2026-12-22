using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>
/// The ontology editor's state (M11.2b): the Core checks as the user types, the underline layer, the YAML/JSON switch,
/// discard, and the comparison with the suggestions with reset and undo.
/// </summary>
public sealed class OntologyEditorModelTests
{
    private static readonly DateTime At = new(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Load_ValidOntology_ReadsItWithoutProblems()
    {
        var model = Loaded(OntologySamples.Billing);

        Assert.NotNull(model.Document);
        Assert.Empty(model.Problems);
        Assert.False(model.IsDirty);
        Assert.Equal(2, model.Document.Classes.Count);
        // One text, read once: a large ontology opens sooner.
        Assert.Same(model.Document, model.SavedDocument);
    }

    [Fact]
    public void Edit_TypoInARange_UnderlinesItWithFch7101()
    {
        var model = Loaded(OntologySamples.Billing);

        model.Edit(OntologySamples.Billing.Replace("range: decimal", "range: decimel", StringComparison.Ordinal));

        var problem = Assert.Single(model.Problems, problem => problem.Issue.Severity == IssueSeverity.Error);
        Assert.Equal(IssueCodes.OntologyUndefinedRange, problem.Issue.Code);
        Assert.NotNull(problem.Span);
        var line = model.Lines()[problem.Span.Value.Line - 1];
        Assert.Contains(line, piece => piece.Severity == IssueSeverity.Error && piece.Text.Contains("decimel", StringComparison.Ordinal));
        Assert.True(model.IsDirty);
        Assert.Equal(1, model.Errors);
    }

    [Fact]
    public void Lines_NoProblems_GivesEachLineAsPlainText()
    {
        var model = Loaded(OntologySamples.Billing);

        var lines = model.Lines();

        Assert.Equal(OntologySamples.Billing.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Length, lines.Count);
        Assert.All(lines, line => Assert.All(line, piece => Assert.Null(piece.Severity)));
        Assert.Equal("name: Billing", Assert.Single(lines[1]).Text);
    }

    [Fact]
    public void Edit_TextThatDoesntRead_HasNoDocumentAndAnError()
    {
        var model = Loaded(OntologySamples.Billing);

        model.Edit("classes: [unclosed");

        Assert.Null(model.Document);
        Assert.True(model.Errors > 0);
        Assert.False(model.SwitchTo(OntologyFormat.Json));
        Assert.Equal(OntologyFormat.Yaml, model.Format);
        Assert.Empty(model.Changes());
    }

    [Fact]
    public void SwitchTo_JsonAndBack_GivesTheSameYaml()
    {
        var canonical = OntologySerializer.Write(OntologySerializer.Read(OntologySamples.Billing).Document!, OntologyFormat.Yaml);
        var model = Loaded(canonical);

        Assert.True(model.SwitchTo(OntologyFormat.Json));
        Assert.StartsWith("{", model.Text, StringComparison.Ordinal);
        Assert.Empty(model.Problems);
        Assert.True(model.SwitchTo(OntologyFormat.Yaml));

        Assert.Equal(canonical, model.Text);
        Assert.False(model.IsDirty);
        Assert.True(model.SwitchTo(OntologyFormat.Yaml));
    }

    [Fact]
    public void Discard_AfterEdits_GoesBackToTheSavedText()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Edit("name: Other");

        model.Discard();

        Assert.Equal(OntologySamples.Billing, model.Text);
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void Sources_UnknownSource_WarnsWithFch7xxx()
    {
        var model = new OntologyEditorModel { Sources = new HashSet<string>(["other"], StringComparer.OrdinalIgnoreCase) };
        model.Load(Ontology(OntologySamples.Billing));

        Assert.Contains(model.Problems, problem => problem.Issue.Code == IssueCodes.OntologyUnknownSource && problem.Issue.Severity == IssueSeverity.Warning);

        model.Sources = new HashSet<string>(["invoices"], StringComparer.OrdinalIgnoreCase);
        model.Recheck();

        Assert.DoesNotContain(model.Problems, problem => problem.Issue.Code == IssueCodes.OntologyUnknownSource);
    }

    [Fact]
    public void Changes_WithoutSuggestions_IsEmpty()
    {
        var model = Loaded(OntologySamples.Billing);

        Assert.Null(model.Suggested);
        Assert.Empty(model.Changes());
        Assert.False(model.Reset(OntologyScope.Whole));
    }

    [Fact]
    public void Changes_DocumentDiffersFromSuggestions_GroupsThemByThing()
    {
        var model = Loaded(OntologySamples.Billing, OntologySamples.Suggested);

        var changes = model.Changes();

        var customer = Assert.Single(changes, thing => thing.Thing == "Customer");
        Assert.True(customer.CanReset);
        Assert.All(customer.Changes, change => Assert.Equal(OntologyChangeKind.Changed, change.Kind));
        Assert.Contains(changes, thing => thing.Thing == "Invoice");
    }

    [Fact]
    public void Reset_OneThing_TakesTheSuggestionAndUndoTakesItBack()
    {
        var model = Loaded(OntologySamples.Billing, OntologySamples.Suggested);

        Assert.True(model.Reset(OntologyScope.ForThing("Customer")));

        Assert.Equal("Drafted from customers.", model.Document!.Classes["Customer"].Description);
        Assert.DoesNotContain(model.Changes(), thing => thing.Thing == "Customer");
        Assert.Equal("thing Customer", model.LastReset);
        Assert.True(model.CanUndo);
        Assert.True(model.IsDirty);

        model.Undo();

        Assert.Equal(OntologySamples.Billing, model.Text);
        Assert.False(model.CanUndo);
        Assert.Null(model.LastReset);
    }

    [Fact]
    public void Reset_Whole_MatchesTheSuggestions()
    {
        var model = Loaded(OntologySamples.Billing, OntologySamples.Suggested);

        Assert.True(model.Reset(OntologyScope.Whole));

        Assert.Empty(model.Changes());
        Assert.Equal("the whole ontology", model.LastReset);
    }

    [Fact]
    public void UndoRedo_AcrossAnEditATypingRunAResetAndAMove_GoInOrder()
    {
        var model = Loaded(OntologySamples.Billing, OntologySamples.Suggested);
        var texts = new List<string> { model.Text };
        model.Apply(document => OntologyMapEdits.Rename(document, "Invoice", "Bill"), "Rename Invoice to Bill");
        texts.Add(model.Text);
        model.Edit(model.Text + "description: M\n");
        model.Edit(model.Text[..^1] + "ine\n");
        texts.Add(model.Text);
        model.Reset(OntologyScope.ForThing("Customer"));
        texts.Add(model.Text);
        model.Place(model.Layout.With("Customer", new ThingPlace(24, 48, 1)), "Move Customer");

        var labels = new List<string>();
        while (model.CanUndo)
        {
            labels.Add(model.UndoLabel);
            model.Undo();
            Assert.Equal(texts[Math.Min(texts.Count - 1, 4 - labels.Count)], model.Text);
        }

        Assert.Equal(["Undo: Move Customer", "Undo reset", "Undo: typing", "Undo: Rename Invoice to Bill"], labels);
        Assert.False(model.IsDirty);
        Assert.False(model.Layout.Things.ContainsKey("Customer"));

        Assert.Equal("Redo: Rename Invoice to Bill", model.RedoLabel);
        model.Redo();
        model.Redo();
        model.Redo();
        Assert.Equal((texts[3], "thing Customer"), (model.Text, model.LastReset));
        model.Redo();
        Assert.Equal(24, model.Layout.Things["Customer"].X);
        Assert.False(model.CanRedo);
    }

    [Fact]
    public void NewEdit_DropsTheRedo()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Apply(document => OntologyMapEdits.Confirm(document, "Customer"), "Confirm Customer");
        model.Undo();
        Assert.True(model.CanRedo);

        model.Apply(document => OntologyMapEdits.Confirm(document, "Invoice"), "Confirm Invoice");

        Assert.False(model.CanRedo);
        Assert.Equal("Redo", model.RedoLabel);
    }

    [Fact]
    public void History_KeepsFiftySteps()
    {
        var model = Loaded(OntologySamples.Billing);
        for (var i = 0; i < OntologyEditorModel.MaxSteps + 10; i++)
        {
            model.Place(model.Layout.With("Customer", new ThingPlace(i, 0, 0)), "Move Customer");
        }

        var undone = 0;
        for (; model.CanUndo; undone++)
        {
            model.Undo();
        }

        Assert.Equal(OntologyEditorModel.MaxSteps, undone);
        Assert.Equal(9, model.Layout.Things["Customer"].X);
    }

    [Fact]
    public void Place_DoesNotMakeTheModelDirty()
    {
        var model = Loaded(OntologySamples.Billing);

        model.Place(model.Layout.With("Customer", new ThingPlace(0, 0, 3)), "Colour Customer");

        Assert.False(model.IsDirty);
        Assert.True(model.CanUndo);
    }

    [Fact]
    public void Rename_CarriesTheThingsPlace()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Settle(model.Layout.With("Customer", new ThingPlace(240, 120, 5)));

        model.Apply(document => OntologyMapEdits.Rename(document, "Customer", "Client"), "Rename Customer to Client");

        Assert.Equal(new ThingPlace(240, 120, 5), model.Layout.Things["Client"]);
        Assert.False(model.Layout.Things.ContainsKey("Customer"));
        model.Undo();
        Assert.Equal(new ThingPlace(240, 120, 5), model.Layout.Things["Customer"]);
    }

    [Fact]
    public void EndTyping_ClosesTheRun()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Edit(OntologySamples.Billing + "# a\n");
        model.EndTyping();
        model.Edit(OntologySamples.Billing + "# b\n");

        model.Undo();

        Assert.EndsWith("# a\n", model.Text, StringComparison.Ordinal);
        Assert.True(model.CanUndo);
    }

    [Fact]
    public void Saved_KeepsTheHistory()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Apply(document => OntologyMapEdits.Rename(document, "Invoice", "Bill"), "Rename Invoice to Bill");

        model.Saved(Ontology(model.Text));

        Assert.False(model.IsDirty);
        model.Undo();
        Assert.Equal(OntologySamples.Billing, model.Text);
        Assert.True(model.IsDirty);
    }

    [Fact]
    public void Discard_IsAStep()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Edit(OntologySamples.Billing + "description: Mine\n");
        model.Discard();

        model.Undo();

        Assert.Contains("description: Mine", model.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_AnEditThatChangesNothing_IsNoStep()
    {
        var model = Loaded(OntologySamples.Billing);

        Assert.False(model.Apply(document => document, "nothing"));

        Assert.False(model.CanUndo);
    }

    [Fact]
    public void UseSuggested_KeepsTheTextBeingEdited()
    {
        var model = Loaded(OntologySamples.Billing);
        model.Edit(OntologySamples.Billing + "description: Mine\n");

        model.UseSuggested(Ontology(OntologySamples.Billing, OntologySamples.Suggested));

        Assert.NotNull(model.Suggested);
        Assert.Contains("description: Mine", model.Text, StringComparison.Ordinal);
        Assert.NotEmpty(model.Changes());
    }

    private static OntologyEditorModel Loaded(string document, string? suggested = null)
    {
        var model = new OntologyEditorModel();
        model.Load(Ontology(document, suggested));
        return model;
    }

    private static OntologyDto Ontology(string document, string? suggested = null) =>
        new(Guid.NewGuid(), "Billing", null, OntologyFormat.Yaml, document, suggested, suggested is null ? null : At, At, At, "ada", 1);
}
