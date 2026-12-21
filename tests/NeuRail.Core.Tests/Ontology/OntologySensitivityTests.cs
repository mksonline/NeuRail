using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>Effective labels (spec §5.5b) and the lowered-label rule (FCH7601, FCH7602).</summary>
public sealed class OntologySensitivityTests
{
    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml.ReplaceLineEndings("\n")).Document!;

    [Fact]
    public void Of_LabelledDetail_UsesItsLabel()
    {
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("email", Invoices.SlotOf("Customer", "email")!));
        Assert.Equal(Sensitivity.Internal, OntologySensitivity.Of("name", Invoices.SlotOf("Customer", "name")!));
    }

    [Fact]
    public void Of_NameLooksPersonal_ConfidentialUntilLowered()
    {
        var slot = new OntologySlot();

        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("phone", slot));
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("contact", slot.WithAnnotation(OntologyAnnotations.Column, "cust_ssn")));
        Assert.Equal(Sensitivity.Public, OntologySensitivity.Of("phone", slot.WithAnnotation(OntologyAnnotations.Sensitivity, "public")));
    }

    [Fact]
    public void Of_FloorIsStricter_Wins()
    {
        var slot = new OntologySlot().WithAnnotation(OntologyAnnotations.Sensitivity, "public");

        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("name", slot, Sensitivity.Confidential));
        Assert.Equal(Sensitivity.Public, OntologySensitivity.Of("name", slot, Sensitivity.Public));
    }

    [Theory]
    [InlineData("secret")]
    [InlineData("99")]
    public void Label_Unknown_IsNull(string text) => Assert.Null(OntologySensitivity.Label(new OntologySlot().WithAnnotation(OntologyAnnotations.Sensitivity, text)));

    [Fact]
    public void Columns_ByColumnName_LinksIncluded()
    {
        var labels = OntologySensitivity.Columns(Invoices, "Invoice");

        Assert.Equal(Sensitivity.Internal, labels["id"]);
        Assert.Equal(Sensitivity.Internal, labels["AMOUNT"]);
        Assert.Equal(Sensitivity.Internal, labels["customer_id"]);
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Columns(Invoices, "Customer")["email"]);
    }

    [Fact]
    public void Apply_LabelsHintsAndFloor()
    {
        var table = new Table("customers", [new("name", ColumnType.Text), new("email", ColumnType.Text), new("phone", ColumnType.Text)], [["Ana", "a@x.io", "416-555-0100"]]) { Truncated = true };

        var plain = OntologySensitivity.Apply(table, null, null);
        var labelled = OntologySensitivity.Apply(table, OntologySensitivity.Columns(Invoices, "Customer"), null);
        var floored = OntologySensitivity.Apply(table, null, Sensitivity.Confidential);

        // With no ontology the name hints tag email and phone (DEC-108); before, the table came back unlabelled.
        Assert.Equal([null, Sensitivity.Confidential, Sensitivity.Confidential], plain.Columns.Select(column => column.Sensitivity));
        Assert.True(plain.Truncated);
        Assert.Equal([Sensitivity.Internal, Sensitivity.Confidential, Sensitivity.Confidential], labelled.Columns.Select(column => column.Sensitivity));
        Assert.True(labelled.Truncated);
        Assert.All(floored.Columns, column => Assert.Equal(Sensitivity.Confidential, column.Sensitivity));
    }

    [Fact]
    public void Apply_NoOntology_TagsAColumnWhoseValuesLookLikeCardNumbers()
    {
        var table = new Table(
            "orders",
            [new("item", ColumnType.Text), new("reference", ColumnType.Text)],
            [["Tea", "4111 1111 1111 1111"], ["Mug", "5500 0000 0000 0004"], ["Pot", "4012 8888 8888 1881"]]);

        var result = OntologySensitivity.Apply(table, null, null);

        Assert.Equal([null, Sensitivity.Confidential], result.Columns.Select(column => column.Sensitivity));
    }

    [Fact]
    public void Apply_NoOntologyAndNothingLooksSensitive_ReturnsTheSameTable()
    {
        var table = new Table("sales", [new("region", ColumnType.Text), new("amount", ColumnType.Number)], [["North", 1200.5m], ["South", 900m], ["East", 12m]]);

        Assert.Same(table, OntologySensitivity.Apply(table, null, null));
    }

    [Fact]
    public void Apply_OntologyLowersEmail_ItsLabelWinsOverTheHint()
    {
        var table = new Table("customers", [new("name", ColumnType.Text), new("email", ColumnType.Text)], [["Ana", "a@x.io"], ["Bo", "b@x.io"], ["Cy", "c@x.io"]]);

        var result = OntologySensitivity.Apply(table, new Dictionary<string, Sensitivity> { ["name"] = Sensitivity.Internal, ["email"] = Sensitivity.Internal }, null);

        Assert.Equal([Sensitivity.Internal, Sensitivity.Internal], result.Columns.Select(column => column.Sensitivity));
    }

    [Fact]
    public void Apply_ARenamedColumn_WhereSomethingIsConfidential_FailsClosed()
    {
        var table = new Table("customers", [new("name", ColumnType.Text), new("contact", ColumnType.Text)], [["Ana", "a@x.io"]]);

        var labelled = OntologySensitivity.Apply(table, OntologySensitivity.Columns(Invoices, "Customer"), null);
        var nothingSecret = OntologySensitivity.Apply(table, OntologySensitivity.Columns(Invoices, "Invoice"), null);

        Assert.Equal([Sensitivity.Internal, Sensitivity.Confidential], labelled.Columns.Select(column => column.Sensitivity));
        Assert.Equal([null, null], nothingSecret.Columns.Select(column => column.Sensitivity));
    }

    [Fact]
    public void Apply_ColumnsOwnLabelIsStricter_Kept()
    {
        var table = new Table("t", [new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }], [["x"]]);

        var result = OntologySensitivity.Apply(table, new Dictionary<string, Sensitivity> { ["email"] = Sensitivity.Public }, Sensitivity.Internal);

        Assert.Same(table, result);
    }

    [Fact]
    public void Check_LoweredWithReason_FCH7601Warning()
    {
        var document = Read("""
            id: https://x/o
            name: o
            classes:
              Customer:
                slots: [email]
                slot_usage:
                  email:
                    annotations:
                      neurail.sensitivity: internal
                      neurail.sensitivity_override:
                        from: confidential
                        reason: Only test data
            slots:
              email: {}
            """);

        var issue = Assert.Single(OntologyValidator.Default.Validate(document), each => each.Code.StartsWith("FCH76", StringComparison.Ordinal));

        Assert.Equal(IssueCodes.SensitivityLowered, issue.Code);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Contains("lowered from confidential to internal: Only test data", issue.Message, StringComparison.Ordinal);
        Assert.Equal("classes.Customer.slot_usage.email.annotations.neurail.sensitivity_override", issue.Path);
    }

    [Fact]
    public void Check_LoweredWithoutReason_FCH7602Error()
    {
        var document = Read("""
            id: https://x/o
            name: o
            slots:
              email:
                annotations:
                  neurail.sensitivity_override:
                    reason: "  "
            """);

        var issues = OntologyValidator.Default.Validate(document).Where(each => each.Code.StartsWith("FCH76", StringComparison.Ordinal)).ToList();

        Assert.Contains(issues, issue => issue.Code == IssueCodes.SensitivityLowered && issue.Message.Contains("to internal.", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Code == IssueCodes.SensitivityLoweredWithoutReason && issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Check_LabelBelowTheSuggestion_WithoutAnOverride_FCH7602()
    {
        var document = Read("""
            id: https://x/o
            name: o
            slots:
              email:
                annotations:
                  neurail.sensitivity: public
              notes:
                annotations:
                  neurail.sensitivity: public
            """);

        var issue = Assert.Single(OntologyValidator.Default.Validate(document), each => each.Code.StartsWith("FCH76", StringComparison.Ordinal));

        Assert.Equal(IssueCodes.SensitivityLoweredWithoutReason, issue.Code);
        Assert.Equal("slots.email.annotations.neurail.sensitivity", issue.Path);
        Assert.Contains("labelled public, below confidential", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CellText_MasksConfidentialValuesOnly()
    {
        var secret = new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential };

        Assert.Equal(SensitivityHints.Mask, SensitivityHints.CellText(secret, "ana@x.io"));
        Assert.Equal(string.Empty, SensitivityHints.CellText(secret, null));
        Assert.Equal("2", SensitivityHints.CellText(new TableColumn("n", ColumnType.Number), 2m));
    }

    [Fact]
    public void Check_NoOverride_NoFCH76() =>
        Assert.DoesNotContain(OntologyValidator.Default.Validate(Invoices), issue => issue.Code.StartsWith("FCH76", StringComparison.Ordinal));
}
