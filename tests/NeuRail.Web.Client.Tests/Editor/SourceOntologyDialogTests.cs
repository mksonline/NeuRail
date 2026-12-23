using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Ontology button of a widget that reads a table, and the dialog that shows and edits what is known of it (R6.6, R6.8).</summary>
public sealed class SourceOntologyDialogTests : ClientTestContext
{
    private const string Document = """
        id: https://neurail.local/onto/hr-db
        name: hr-db
        classes:
          Employee:
            slots: [EmpID, Email, contact, mgr]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: draft }
          Team:
            slots: [title]
            annotations: { neurail.source: hr-db, neurail.table: Teams, neurail.status: draft }
        slots:
          EmpID: { range: integer, identifier: true }
          Email: { required: true, annotations: { neurail.sensitivity: confidential } }
          contact: { annotations: { neurail.sensitivity: confidential } }
          mgr: { range: Employee, annotations: { neurail.column: MgrID, neurail.status: draft } }
          title: {}
        """;

    // A widget of no known type: only its descriptor says what it reads.
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.TableReader]);
    private readonly EditorSession _session;
    private readonly EditorNode _node;
    private readonly IRenderedComponent<MudDialogProvider> _dialogs;

    public SourceOntologyDialogTests()
    {
        JSInterop.SetupModule(WorkflowCanvas.ModulePath).Mode = JSRuntimeMode.Loose;
        _session = new EditorSession(_model, Guid.NewGuid());
        _session.SetDatabaseCredentials(["hr-db"]);
        _node = _model.AddNode(TestWidgets.TableReader.TypeId, 0, 0);
        _dialogs = RenderHosts();
    }

    [Fact]
    public void Card_AWidgetThatGivesATableSource_HasTheButton()
    {
        var text = _model.AddNode("flowchemy.text-input", 0, 0);

        Assert.Single(Card(_node).FindAll(".ontology"));
        Assert.Empty(Card(text).FindAll(".ontology"));
    }

    [Fact]
    public void Open_ATable_ShowsItsDetailsWithTheirTagsAndWhy()
    {
        Set("database", "hr-db");
        Set("object", "Employees");
        Api.Described = Describe(valuesSeen: false);

        Open();

        _dialogs.WaitForAssertion(() => Assert.Equal("Employees", _dialogs.Find("#source-title").TextContent));
        Assert.Equal(new SourceDescriptionRequestDto("hr-db", "Employees"), Api.LastDescribed);
        Assert.Equal(
            ["EmpID EmpID Whole number ID", "Email Email Text required, confidential", "contact contact Text confidential"],
            _dialogs.FindAll("#thing-table tbody tr").Select(row => string.Join(' ', row.Children.SelectMany(cell => cell.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))));
        Assert.Equal("NeuRail tagged Email (its name), contact (its values).", _dialogs.Find("#source-tags").TextContent);
        Assert.StartsWith("From hr-db. Described 23 Dec 2026", _dialogs.Find("#source-described").TextContent, StringComparison.Ordinal);
        Assert.Contains("when a run reads", _dialogs.Find("#source-unseen").TextContent, StringComparison.Ordinal);
        Assert.Empty(_dialogs.FindAll("#source-change"));
    }

    [Fact]
    public void Source_HidesWhatItCantKeep()
    {
        OpenEmployees();

        // The graph is to look at, and the panel offers only what a source keeps.
        Assert.Empty(_dialogs.FindAll(".tick, .handle, .fold, .verdict, #graph-add, #graph-tidy, #graph-find, #graph-guess, #graph-help"));
        _dialogs.On("#detail-contact", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Single(_dialogs.FindAll("#detail-settings")));
        Assert.Empty(_dialogs.FindAll("#thing-remove, #thing-tie, .colours, #add-detail, #thing-peek, #detail-column, #detail-kind, #detail-id, #detail-required, #detail-rules, #detail-thing, #detail-remove, #panel-wide, #panel-focus"));
        Assert.NotEmpty(_dialogs.FindAll("#thing-name"));
        Assert.Equal(["detail-aliases", "detail-confidential", "detail-meaning", "detail-name", "detail-usable"], _dialogs.FindAll("#detail-settings input").Select(each => each.Id).Order(StringComparer.Ordinal));

        _dialogs.On("#thing-links button", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Single(_dialogs.FindAll("#link-details")));
        Assert.Empty(_dialogs.FindAll("#link-wording, #link-many, #link-required, #link-match, #link-check, #link-swap, #link-back, #link-remove"));

        _dialogs.On("#panel-elsewhere, #panel-back", each => each.Click());
        Assert.Empty(_dialogs.FindAll("#ontology-name, #overview-check, #overview-add-source"));
        Assert.Empty(_dialogs.FindAll("#source-unseen"));
    }

    [Fact]
    public void Edit_RenameAndLower_SavesTheMergedDocument()
    {
        OpenEmployees();
        Assert.True(_dialogs.Find("#source-save").HasAttribute("disabled"));

        _dialogs.On("#thing-meaning", each => each.Change("One person we employ"));
        _dialogs.On("#detail-contact", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Single(_dialogs.FindAll("#detail-confidential")));
        _dialogs.On("#detail-meaning", each => each.Change("How to reach them"));
        _dialogs.On("#detail-confidential", each => each.Change(false));

        // Nothing changes before it says why.
        _dialogs.WaitForAssertion(() => Assert.Contains("Every Data Table here with no ontology named", _dialogs.Find("#detail-lower label").TextContent, StringComparison.Ordinal));
        Assert.True(_dialogs.Find("#lower-confirm").HasAttribute("disabled"));
        _dialogs.On("#lower-reason", each => each.Input("only test data"));
        _dialogs.On("#lower-confirm", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Equal("Unsaved changes", _dialogs.Find("#source-state").TextContent));
        _dialogs.On("#source-save", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.Equal(string.Empty, _dialogs.Find("#source-state").TextContent));
        var saved = Api.LastSourceSaved!;
        Assert.Equal(("hr-db", "Employees", 3, "abc"), (saved.Source, saved.Objects[0].Name, saved.Objects[0].Version, saved.Objects[0].Described));
        var document = OntologySerializer.Read(saved.Document, saved.Format).Document!;
        Assert.Equal("One person we employ", document.Classes["Employee"].Description);
        Assert.Equal("How to reach them", document.SlotOf("Employee", "contact")!.Description);
        Assert.Equal("internal", document.SlotOf("Employee", "contact")!.Annotation(OntologyAnnotations.Sensitivity));

        // What someone allowed with a reason is no problem to look at each time.
        Assert.Contains("Problems 0", _dialogs.Find("#source-ontology .panel").TextContent, StringComparison.Ordinal);

        // The text is the same document, and the next save goes over this one.
        Assert.Contains("only test data", saved.Document, StringComparison.Ordinal);
        _dialogs.On("#thing-meaning", each => each.Change("Someone we employ"));
        _dialogs.WaitForAssertion(() => Assert.False(_dialogs.Find("#source-save").HasAttribute("disabled")));
        _dialogs.On("#source-save", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Equal(4, Api.LastSourceSaved!.Objects[0].Version));
    }

    [Fact]
    public void Edit_Undo_TakesItBack()
    {
        OpenEmployees();

        _dialogs.On("#thing-meaning", each => each.Change("One person we employ"));
        _dialogs.WaitForAssertion(() => Assert.False(_dialogs.Find("#source-undo").HasAttribute("disabled")));
        _dialogs.On("#source-undo", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.True(_dialogs.Find("#source-save").HasAttribute("disabled")));
        Assert.Equal(string.Empty, _dialogs.Find("#thing-meaning").GetAttribute("value") ?? string.Empty);
    }

    [Fact]
    public void Edit_RenamedThenReset_LeavesOneDetailForItsColumn()
    {
        OpenEmployees();
        _dialogs.On("#detail-contact", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Single(_dialogs.FindAll("#detail-name")));
        _dialogs.On("#detail-name", each => each.Change("reach"));
        _dialogs.WaitForAssertion(() => Assert.NotEmpty(_dialogs.FindAll("#detail-reach")));

        _dialogs.On("#thing-reset", each => each.Click());

        // A name no thing has any more couldn't be saved.
        _dialogs.WaitForAssertion(() => Assert.NotEmpty(_dialogs.FindAll("#detail-contact")));
        _dialogs.On("#thing-meaning", each => each.Change("One person we employ"));
        _dialogs.WaitForAssertion(() => Assert.False(_dialogs.Find("#source-save").HasAttribute("disabled")));
        _dialogs.On("#source-save", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.NotNull(Api.LastSourceSaved));
        Assert.DoesNotContain("reach", Api.LastSourceSaved!.Document, StringComparison.Ordinal);
    }

    [Fact]
    public void Changed_IsSaidOnceAndAcceptingStopsIt()
    {
        Api.Described = Describe(valuesSeen: true) is var opened ? opened with { Objects = [opened.Objects[0] with { Moved = true, Marks = [new("contact", false, "text", "a whole number")] }] } : null;
        OpenEmployees(set: false);

        Assert.Equal(
            ["It is read from another server, database or folder than when this was last saved", "contact, which you edited, was text and is a whole number"],
            _dialogs.FindAll("#source-change li").Select(line => line.TextContent));
        var text = Api.Described!.Document;
        _dialogs.On("#source-accept", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.Empty(_dialogs.FindAll("#source-change")));
        Assert.Equal(text, Api.LastSourceSaved!.Document);
    }

    [Fact]
    public void Gone_IsUnderlinedAndMarkedAndCanBeRemoved()
    {
        var opened = Describe(valuesSeen: true);
        Api.Described = opened with
        {
            Generated = Document.Replace("[EmpID, Email, contact, mgr]", "[EmpID, Email, mgr]", StringComparison.Ordinal),
            Objects = [opened.Objects[0] with { Marks = [new("contact", true, "text", "gone")] }],
        };
        OpenEmployees(set: false);

        // On the graph, in the problems and in the text.
        Assert.Single(_dialogs.FindAll("[data-node='Employee'] .badge.warning"));
        Assert.Contains("1 problem", _dialogs.Find("[data-node='Employee']").GetAttribute("aria-label"), StringComparison.Ordinal);
        _dialogs.FindAll(".mud-tab")[1].Click();
        _dialogs.WaitForAssertion(() => Assert.NotEmpty(_dialogs.FindAll(".backdrop .problem.warning")));

        _dialogs.On("#detail-contact", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Contains("no longer has this column", _dialogs.Find("#detail-gone").TextContent, StringComparison.Ordinal));
        _dialogs.On("#detail-remove", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Empty(_dialogs.FindAll("#detail-contact")));
        _dialogs.On("#source-save", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.DoesNotContain("contact", Api.LastSourceSaved?.Document ?? "contact", StringComparison.Ordinal));
    }

    [Fact]
    public void Save_409_KeepsWhatWasTyped()
    {
        OpenEmployees();
        Api.FailWith(nameof(IOntologyApi.SaveSourceAsync), new ApiException("The source changed elsewhere.", 409));

        _dialogs.On("#thing-meaning", each => each.Change("One person we employ"));
        _dialogs.WaitForAssertion(() => Assert.False(_dialogs.Find("#source-save").HasAttribute("disabled")));
        _dialogs.On("#source-save", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.Contains("while you were editing", _dialogs.Find("#source-save-problem").TextContent, StringComparison.Ordinal));
        Assert.Equal("One person we employ", _dialogs.Find("#thing-meaning").GetAttribute("value"));
        Assert.Equal("Unsaved changes", _dialogs.Find("#source-state").TextContent);
    }

    [Fact]
    public void Close_Unsaved_Asks()
    {
        OpenEmployees();
        _dialogs.On("#thing-meaning", each => each.Change("One person we employ"));
        _dialogs.WaitForAssertion(() => Assert.Equal("Unsaved changes", _dialogs.Find("#source-state").TextContent));

        _dialogs.On("#source-close", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Contains("isn't saved", _dialogs.Markup, StringComparison.Ordinal));
        _dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Keep editing").Click();
        _dialogs.WaitForAssertion(() => Assert.DoesNotContain("Keep editing", _dialogs.Markup, StringComparison.Ordinal));
        Assert.Single(_dialogs.FindAll("#source-ontology"));

        _dialogs.On("#source-close", each => each.Click());
        _dialogs.WaitForAssertion(() => Assert.Contains("isn't saved", _dialogs.Markup, StringComparison.Ordinal));
        _dialogs.FindAll("button").Last(button => button.TextContent.Trim() == "Close").Click();
        _dialogs.WaitForAssertion(() => Assert.Empty(_dialogs.FindAll("#source-ontology")));
    }

    [Fact]
    public void Close_Saved_AsksNothing()
    {
        OpenEmployees();

        _dialogs.On("#source-close", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.Empty(_dialogs.FindAll("#source-ontology")));
    }

    [Fact]
    public void MoreThanTwentyTables_SaysSo()
    {
        Api.Described = Describe(valuesSeen: true) with { More = 3 };
        OpenEmployees(set: false);

        Assert.Contains("the first 2 are here, 3 are not", _dialogs.Find("#source-more").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_AQueryOnTwoTables_TheCircleChosenShowsItsDetails()
    {
        Set("database", "hr-db");
        Set("select", "SELECT * FROM Employees, Teams");
        Api.Described = Describe(valuesSeen: true);
        Open();

        _dialogs.WaitForAssertion(() => Assert.NotEmpty(_dialogs.FindAll("[data-node='Team']")));
        _dialogs.On("[data-node='Team']", each => each.Click());

        _dialogs.WaitForAssertion(() => Assert.Equal("Teams", _dialogs.Find("#source-title").TextContent));
        Assert.Equal("SELECT * FROM Employees, Teams", Api.LastDescribed!.Query);
    }

    [Fact]
    public void Open_ItChanged_SaysWhat()
    {
        Set("database", "hr-db");
        Set("object", "Employees");
        Api.Described = Describe(valuesSeen: true, new SourceChangeDto(["Grade"], ["Phone", "Fax"], []));

        Open();

        _dialogs.WaitForAssertion(() => Assert.Equal(["Employees: New: Grade", "Employees: Gone: Phone, Fax"], _dialogs.FindAll("#source-change li").Select(line => line.TextContent)));
    }

    [Fact]
    public void Open_ASheet_AsksForItsFile()
    {
        Set("store", "$store:Data");
        Set("file", "pay.xlsx");
        Set("tab", "May");
        Api.Described = Describe(valuesSeen: true);

        Open();

        Assert.Equal(new SourceDescriptionRequestDto("$store:Data", Path: "pay.xlsx", Sheet: "May"), Api.LastDescribed);
    }

    [Fact]
    public void Open_NotSetUp_SaysWhatToDoAndAsksNothing()
    {
        Set("database", "hr-db");

        Open();

        Assert.Contains("Pick a database and a table", _dialogs.Find("#source-problem").TextContent, StringComparison.Ordinal);
        Assert.Null(Api.LastDescribed);
    }

    [Fact]
    public void Open_TheServerCantReadIt_SaysItsReason()
    {
        Set("database", "hr-db");
        Set("object", "pay");
        Api.FailWith(nameof(IOntologyApi.DescribeSourceAsync), new ApiException("NeuRail can't describe this.", 400, new Dictionary<string, string[]> { ["source"] = ["Write its schema too: hr.pay or sales.pay."] }));

        Open();

        _dialogs.WaitForAssertion(() => Assert.Equal("Write its schema too: hr.pay or sales.pay.", _dialogs.Find("#source-problem").TextContent.Trim()));
    }

    [Fact]
    public void Open_ASourceThatIsGone_SaysSo()
    {
        Set("database", "hr-db");
        Set("object", "Employees");

        Open();

        _dialogs.WaitForAssertion(() => Assert.Contains("doesn't have this database or store", _dialogs.Find("#source-problem").TextContent, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Editors.Table)]
    [InlineData(Editors.Sheet)]
    public void Registry_TheTwoNewEditors_AreTextFields(string editor) => Assert.Equal(typeof(TextPropertyEditor), new PropertyEditorRegistry().Find(editor));

    private static SourceDescriptionsDto Describe(bool valuesSeen, SourceChangeDto? change = null) => new(
        Document,
        [
            new("Employee", "hr-db", "Employees", new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), valuesSeen, new Dictionary<string, SensitivityHintReason> { ["Email"] = SensitivityHintReason.Name, ["contact"] = SensitivityHintReason.Values }, change, 3, "abc"),
            new("Team", "hr-db", "Teams", new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), valuesSeen, new Dictionary<string, SensitivityHintReason>()),
        ],
        Document);

    private void Set(string property, string value) => _model.SetProperty(_node.Id, property, JsonValue.Create(value));

    private void OpenEmployees(bool set = true)
    {
        Set("database", "hr-db");
        Set("object", "Employees");
        Api.Described = set ? Describe(valuesSeen: true) : Api.Described;
        Open();
        _dialogs.WaitForAssertion(() => Assert.NotEmpty(_dialogs.FindAll("#thing-table")));
    }

    private void Open() => Card(_node).On(".ontology", button => button.Click());

    private IRenderedComponent<NodeCard> Card(EditorNode node) => Render<NodeCard>(parameters => parameters.Add(card => card.Node, _model.Find(node.Id)!).AddCascadingValue(_session));
}
