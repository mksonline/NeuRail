using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>The one rule for a column's label (R6.11): the strictest detail that reads it, however its table is written.</summary>
public sealed class OntologyColumnLabelsTests
{
    private static OntologySlot Slot(string? label = null, string? column = null) =>
        new OntologySlot().WithAnnotation(OntologyAnnotations.Sensitivity, label).WithAnnotation(OntologyAnnotations.Column, column);

    private static OntologyDocument Document(params (string Thing, string Source, string? Table, (string Detail, OntologySlot Slot)[] Details)[] things) => new()
    {
        Classes = OntologyMap.Of([.. things.Select(thing => (thing.Thing, new OntologyClass
        {
            Slots = [.. thing.Details.Select(detail => detail.Detail)],
            SlotUsage = OntologyMap.Of(thing.Details),
        }.WithAnnotation(OntologyAnnotations.Source, thing.Source).WithAnnotation(OntologyAnnotations.Table, thing.Table)))]),
        Slots = OntologyMap.Of([.. things.SelectMany(thing => thing.Details).Select(detail => detail.Detail).Distinct().Select(name => (name, new OntologySlot()))]),
    };

    [Fact]
    public void On_TwoDetailsOnOneColumn_TakesTheStricter()
    {
        var why = Slot("internal", "Note") with { Annotations = Slot("internal", "Note").Annotations.SetItem(OntologyAnnotations.SensitivityOverride, OntologyValue.Map(OntologyMap.Of(("reason", OntologyValue.Of(" test data "))))) };
        var labels = new OntologyColumnLabels(Document(("Pay", "db", "pay", [("remark", why), ("memo", Slot("confidential", "NOTE")), ("amount", Slot())])));

        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("db", "pay"), "note"));
        Assert.Equal(Sensitivity.Internal, labels.On(OntologyTableKey.Of("db", "pay"), "amount"));
        Assert.Null(labels.On(OntologyTableKey.Of("db", "pay"), "other"));
        var note = Assert.Single(labels.Columns, column => column.Column == "Note");
        Assert.Equal([new("Pay", "remark", Sensitivity.Internal, true, "test data"), new("Pay", "memo", Sensitivity.Confidential, true, null)], note.Details);
        Assert.False(Assert.Single(labels.Columns, column => column.Column == "amount").Details[0].IsStated);
    }

    [Fact]
    public void On_FileWrittenAnotherWay_IsTheSameColumn()
    {
        var labels = new OntologyColumnLabels(Document(
            ("Pay", "$store:Data", "hr/pay.csv", [("note", Slot())]),
            ("Slip", "Files in $store:Data", "/HR\\pay.csv", [("remark", Slot("confidential", "note"))])));

        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("$store:Data", "hr/pay.csv"), "Note"));
        Assert.Single(labels.Columns);
    }

    [Fact]
    public void On_WorkbookWithNoSheet_CountsForEverySheet()
    {
        var labels = new OntologyColumnLabels(Document(
            ("One", "$store:Data", "b.xlsx#One", [("note", Slot("confidential"))]),
            ("Two", "$store:Data", "b.xlsx#Two", [("note", Slot())]),
            ("Any", "$store:Data", "b.xlsx", [("memo", Slot("confidential"))])));

        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("$store:Data", "b.xlsx"), "note"));
        Assert.Equal(Sensitivity.Internal, labels.On(OntologyTableKey.Of("$store:Data", "b.xlsx#Two"), "note"));
        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("$store:Data", "b.xlsx#Two"), "memo"));
    }

    [Fact]
    public void On_TwoSchemasOneName_TakesTheStricter()
    {
        var labels = new OntologyColumnLabels(Document(("Hr", "db", "hr.pay", [("note", Slot())]), ("Sales", "DB", "[sales].[pay]", [("note", Slot("confidential"))])));

        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("db", "hr.pay"), "note"));
    }

    [Theory]
    [InlineData("name", "name,file,link")]
    [InlineData("file", "name,file,link")]
    [InlineData("link", "link")]
    public void On_Folder_AFilesPlaceIsNoLessThanItsName(string confidential, string expected)
    {
        var labels = new OntologyColumnLabels(OntologySerializer.Read($$"""
            classes:
              Passport: { slots: [name, file, link], annotations: { neurail.source: "$store:HR", neurail.table: passports/ } }
              List: { slots: [name, link], annotations: { neurail.source: "$store:HR", neurail.table: passports.csv } }
            slots:
              name: {}
              file: {}
              link: {}
            """.ReplaceLineEndings("\n").Replace($"  {confidential}: {{}}", $"  {confidential}: {{ annotations: {{ neurail.sensitivity: confidential }} }}", StringComparison.Ordinal), OntologyFormat.Yaml).Document!);

        var folder = OntologyTableKey.Of("$store:HR", "passports/");
        Assert.Equal(expected, string.Join(',', new[] { "name", "file", "link" }.Where(column => labels.On(folder, column) == Sensitivity.Confidential)));
        // A file's columns of those names are plain columns.
        Assert.Equal(confidential == "link", labels.On(OntologyTableKey.Of("$store:HR", "passports.csv"), "link") == Sensitivity.Confidential);
    }

    [Fact]
    public void Columns_LinkKeyColumn_IsListed()
    {
        var labels = new OntologyColumnLabels(Document(
            ("Pay", "db", "pay", [("person", Slot("confidential", "emp_id") with { Range = "Person" })]),
            ("Person", "db", "staff", [("emp_id", Slot())])));

        Assert.Equal(["emp_id", "emp_id"], labels.Columns.Select(column => column.Column));
        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Of("db", "pay"), "EMP_ID"));
        Assert.Equal(Sensitivity.Internal, labels.On(OntologyTableKey.Of("db", "staff"), "EMP_ID"));
    }

    [Fact]
    public void OnSource_TakesTheStrictestOfItsTables_AndAThingWithNoTableIsNoTables()
    {
        var labels = new OntologyColumnLabels(Document(
            ("Pay", "db", "pay", [("note", Slot())]), ("Idea", "DB", null, [("note", Slot("confidential"))]), ("Other", "shop", "pay", [("total", Slot("confidential"))])));

        Assert.Equal(Sensitivity.Confidential, labels.OnSource("db", "NOTE"));
        Assert.Null(labels.OnSource("db", "total"));
        Assert.Equal(Sensitivity.Internal, labels.On(OntologyTableKey.Of("db", "pay"), "note"));
        Assert.Equal(Sensitivity.Confidential, labels.On(OntologyTableKey.Nowhere("Idea"), "note"));
    }

    [Theory]
    [InlineData("LineManager", "line_manager")]
    [InlineData("Line_Manager", "line_manager")]
    [InlineData("MgrID", "mgr_id")]
    [InlineData("HTMLPage", "htmlpage")]
    [InlineData("", "")]
    public void Snake_IsSmallLettersWithUnderscores(string name, string snake) => Assert.Equal(snake, OntologyNames.Snake(name));

    [Theory]
    [InlineData("MgrID", "Employee", "mgr")]
    [InlineData("mgr_id", "Employee", "mgr")]
    [InlineData("ID", "LineManager", "line_manager")]
    [InlineData("", "Employee", "employee")]
    public void SelfLinkName_IsTheColumnsUnlessItIsOnlyAnId(string column, string target, string name) => Assert.Equal(name, OntologyNames.SelfLinkName(column, target));
}
