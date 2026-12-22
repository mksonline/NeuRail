using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>The context pack and the reads Chat plans (spec §5.6): confirmed only, within the budget.</summary>
public sealed class OntologyContextPackTests
{
    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    [Theory]
    [InlineData("How much was invoiced last year?", new[] { "Invoice" })]
    [InlineData("Which customers have the biggest invoices?", new[] { "Customer", "Invoice" })]
    [InlineData("list every Customer's email", new[] { "Customer" })]
    [InlineData("when was it issued", new[] { "Invoice" })]
    [InlineData("what is the weather", new[] { "Customer", "Invoice" })]
    public void Touched_ByNameAndSimpleEndings_ConfirmedOnly(string question, string[] expected) =>
        Assert.Equal(expected, OntologyContextPackBuilder.Touched(Invoices, question));

    [Fact]
    public void Touched_DraftThingNamed_LeftOut() =>
        Assert.DoesNotContain("Payment", OntologyContextPackBuilder.Touched(Invoices, "payments by customer"));

    [Fact]
    public void Touched_ByAliasOrDetail()
    {
        var aliased = Invoices with { Classes = Invoices.Classes.SetItem("Customer", Invoices.Classes["Customer"] with { Aliases = ["client"] }) };

        Assert.Equal(["Customer"], OntologyContextPackBuilder.Touched(aliased, "top clients"));
        Assert.Equal(["Invoice"], OntologyContextPackBuilder.Touched(Invoices, "sum of the amounts"));
    }

    [Fact]
    public void Build_NamesThingsDetailsAndConfirmedLinks_NotValues()
    {
        var pack = OntologyContextPackBuilder.Build(Invoices, "total invoiced per customer");

        Assert.Equal(["Customer", "Invoice"], pack.Things);
        var link = Assert.Single(pack.Links);
        Assert.Equal(new OntologyPackLink("Invoice", "customer", "Customer", false), link);
        Assert.Contains("- Customer: One customer we bill. Details: id (identifier, integer), name, email (confidential: values masked). In invoices, customers.", pack.Text, StringComparison.Ordinal);
        Assert.Contains("- Each Invoice customer → one Customer (match Invoice.customer_id with Customer.id)", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Payment", pack.Text, StringComparison.Ordinal);
        Assert.False(pack.Truncated);
    }

    [Fact]
    public void Build_InvoicesFixture_GivesTheSameTextAsBefore() =>
        Assert.Equal(
            NeuRail.TestKit.Fixtures.ReadOntology("Written.invoices.pack.txt").ReplaceLineEndings("\n").TrimEnd('\n'),
            OntologyContextPackBuilder.Build(Invoices, "total invoiced per customer").Text);

    [Fact]
    public void Build_OverBudget_CutAndSaysSo()
    {
        var pack = OntologyContextPackBuilder.Build(Invoices, "customers and invoices", budgetTokens: 100);

        Assert.True(pack.Truncated);
        Assert.True(pack.Text.Length <= (100 * OntologyContextPackBuilder.CharactersPerToken) + 40);
        Assert.EndsWith("(More was left out to fit.)", pack.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_BudgetTooSmall_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => OntologyContextPackBuilder.Build(Invoices, "x", 99));

    [Fact]
    public void Reads_ConfirmedColumnsUnderTheOntology_ThroughLinkedSources()
    {
        TableSource[] sources = [new("invoices", "customers", "Sales") { Floor = Sensitivity.Internal }];

        var (reads, skipped) = OntologyContextPackBuilder.Reads(Invoices, ["Customer", "Invoice", "Payment", "Nobody"], sources, null, 50);

        Assert.Equal(["Customer", "Invoice"], reads.Select(read => read.Thing));
        var customer = reads[0];
        Assert.Equal("customers", customer.Query.Table);
        Assert.Equal("invoices", customer.Query.Connection.Name);
        Assert.Equal("Sales", customer.Query.Ontology);
        Assert.Equal(Sensitivity.Internal, customer.Query.Floor);
        Assert.Equal(50, customer.Query.MaxRows);
        Assert.Equal("SELECT id, name, email FROM customers (at most 50 rows, confirmed details only)", customer.Statement);
        Assert.Equal("SELECT id, customer_id, amount, issued FROM invoices (at most 50 rows, confirmed details only)", reads[1].Statement);
        Assert.Equal(["Payment: not confirmed", "Nobody: not confirmed"], skipped);
    }

    [Fact]
    public void Reads_SourceNotLinkedOrNoOntology_Skipped()
    {
        var notLinked = OntologyContextPackBuilder.Reads(Invoices, ["Customer"], [new TableSource("crm", "customers", "Sales")], null, 10);
        var noName = OntologyContextPackBuilder.Reads(Invoices, ["Customer"], null, null, 10);
        var anySource = OntologyContextPackBuilder.Reads(Invoices, ["Customer"], null, "Sales", 10);

        Assert.Equal(["Customer: its source invoices isn't linked"], notLinked.Skipped);
        Assert.Equal(["Customer: no ontology to check the read against"], noName.Skipped);
        Assert.Single(anySource.Reads);
    }

    [Fact]
    public void Reads_NoSourceNoDetailsOrNotATable_Skipped()
    {
        var yaml = """
            id: https://x/o
            name: o
            classes:
              Loose:
                slots: [a]
                annotations: { neurail.status: confirmed }
              Empty:
                annotations: { neurail.status: confirmed, neurail.source: db, neurail.table: t }
              Doc:
                slots: [a]
                annotations: { neurail.status: confirmed, neurail.source: "$store:Docs", neurail.table: notes.pdf }
              Sheet:
                slots: [a]
                annotations: { neurail.status: confirmed, neurail.source: "$store:Docs", neurail.table: data/sales.CSV }
            slots:
              a: {}
            """;
        var document = OntologySerializer.Read(yaml.ReplaceLineEndings("\n")).Document!;

        var (reads, skipped) = OntologyContextPackBuilder.Reads(document, ["Loose", "Empty", "Doc", "Sheet"], null, "o", 10);

        Assert.Equal(["Loose: no source or table", "Empty: no confirmed details", "Doc: only CSV files and Excel sheets are read as tables"], skipped);
        var sheet = Assert.Single(reads);
        Assert.Equal("Docs", sheet.Query.Store);
        Assert.Equal("data/sales.CSV", sheet.Query.Path);
    }

    [Theory]
    [InlineData("a/book.xlsx#Orders", "a/book.xlsx", "Orders")]
    [InlineData("book.XLSX#Q1 #2", "book.XLSX", "Q1 #2")]
    [InlineData("q#1.xlsx#b.xlsx#c", "q#1.xlsx", "b.xlsx#c")]
    public void QueryFor_SheetInAStore_ReadsThatSheet(string table, string path, string sheet)
    {
        var query = OntologyContextPackBuilder.QueryFor("$store:Docs", table, 5)!;

        Assert.Equal((path, sheet), (query.Path, query.Sheet));
        Assert.Equal(table, SheetPath.Join(path, sheet));
    }

    [Theory]
    [InlineData("book.xlsx")]
    [InlineData("book.xlsx#")]
    [InlineData("notes.docx#Orders")]
    public void QueryFor_FileThatIsNotOneTable_IsSkipped(string table) =>
        Assert.Null(OntologyContextPackBuilder.QueryFor("$store:Docs", table, 5));

    [Fact]
    public void QueryFor_TsvInAStore_IsAFileRead()
    {
        var query = OntologyContextPackBuilder.QueryFor("$store:Docs", "a.tsv", 5)!;

        Assert.Equal("Docs", query.Store);
        Assert.True(query.Connection.IsEmpty);
    }
}
