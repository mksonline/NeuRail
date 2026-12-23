using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Ontology button of a widget that reads a table, and its read-only dialog (R6.6).</summary>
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
          Email: { required: true }
          contact: {}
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
            ["EmpID EmpID Whole number, the ID", "Email Email Text, required Confidential from its name", "contact contact Text Confidential from its values", "mgr MgrID Link to Employee"],
            _dialogs.FindAll("#source-details tbody tr").Select(row => string.Join(' ', row.Children.SelectMany(cell => cell.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))));
        Assert.StartsWith("From hr-db. Described 23 Dec 2026", _dialogs.Find("#source-described").TextContent, StringComparison.Ordinal);
        Assert.Contains("when a run reads", _dialogs.Find("#source-unseen").TextContent, StringComparison.Ordinal);
        Assert.Empty(_dialogs.FindAll("#source-change"));
    }

    [Fact]
    public void Open_ItOnlyShows()
    {
        Set("database", "hr-db");
        Set("object", "Employees");
        Api.Described = Describe(valuesSeen: true);

        Open();

        _dialogs.WaitForAssertion(() => Assert.Equal(2, _dialogs.FindAll("[data-node]").Count));
        Assert.Empty(_dialogs.FindAll(".tick, .handle, .fold, .verdict, #graph-add, #graph-tidy, #graph-find, #graph-guess, #graph-help"));
        Assert.Empty(_dialogs.FindAll("#source-unseen"));
        Assert.DoesNotContain("draft", string.Join(' ', _dialogs.FindAll("[aria-label]").Select(each => each.GetAttribute("aria-label"))), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["Close"], _dialogs.FindAll(".mud-dialog-actions button").Select(button => button.TextContent.Trim()));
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

        _dialogs.WaitForAssertion(() => Assert.Equal(["New: Grade", "Gone: Phone, Fax"], _dialogs.FindAll("#source-change li").Select(line => line.TextContent)));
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
            new("Employee", "hr-db", "Employees", new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), valuesSeen, new Dictionary<string, SensitivityHintReason> { ["Email"] = SensitivityHintReason.Name, ["contact"] = SensitivityHintReason.Values }, change),
            new("Team", "hr-db", "Teams", new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), valuesSeen, new Dictionary<string, SensitivityHintReason>()),
        ]);

    private void Set(string property, string value) => _model.SetProperty(_node.Id, property, JsonValue.Create(value));

    private void Open() => Card(_node).On(".ontology", button => button.Click());

    private IRenderedComponent<NodeCard> Card(EditorNode node) => Render<NodeCard>(parameters => parameters.Add(card => card.Node, _model.Find(node.Id)!).AddCascadingValue(_session));
}
