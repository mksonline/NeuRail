using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Data;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>Data Table (R2.10): what it asks <see cref="IDataTableSource"/> for, and its checks.</summary>
public sealed class DataTableWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_DatabaseTable_AsksTheSourceAndOutputsTheTable()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(
            w =>
            {
                w.Connection = new CredentialRef("Invoices");
                w.TableName = " Invoices ";
                w.MaxRows = 50;
                w.TimeoutSeconds = DataTableWidget.MaxTimeoutSeconds;
                w.Name = "Bills";
            },
            services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        Assert.Same(source.Result, harness.Output(w => w.Table));
        Assert.Null(source.Query!.Ontology);
        var query = source.Query!;
        Assert.Equal(("Invoices", "Invoices", (string?)null, 50, "Bills"), (query.Connection.Name, query.Table, query.Sql, query.MaxRows, query.Name));
        Assert.Equal(TimeSpan.FromSeconds(DataTableWidget.MaxTimeoutSeconds), query.Timeout);
        Assert.Null(query.Store);
    }

    [Fact]
    public async Task Execute_NoOntology_SaysWhichColumnsWereTaggedWhyAndHowToChangeIt()
    {
        // What the source returns for people.csv with no ontology: email by its name, contact by its values (DEC-108).
        var people = new Table(
            "people",
            [new TableColumn("name", ColumnType.Text), new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new TableColumn("contact", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new TableColumn("city", ColumnType.Text)],
            [["Ana", "a@x.io", "ana@example.com", "Lima"], ["Bo", "b@x.io", "bo@example.com", "Oslo"], ["Cy", "c@x.io", "cy@example.com", "Rome"]]);
        var harness = new WidgetTestHarness<DataTableWidget>(
            w => { w.Store = "$store:Data"; w.Path = "people.csv"; },
            services => services.AddSingleton<IDataTableSource>(new FakeSource { Result = people }));

        await harness.RunAsync(Token);

        var issue = Assert.Single(harness.Context.Reported);
        Assert.Equal((IssueCodes.ColumnsTaggedByHints, IssueSeverity.Info), (issue.Code, issue.Severity));
        Assert.Equal("2 columns were tagged Confidential and masked: email (its name), contact (its values).", issue.Message);
        Assert.Contains("press Ontology on this widget and untick Confidential for it, with a reason", issue.Recommendation, StringComparison.Ordinal);
        Assert.DoesNotContain("a@x.io", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ATagThisReadCouldNotTell_SaysItWasKnown()
    {
        var people = new Table("people", [new TableColumn("contact", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }], [["ana@example.com"]]);
        var harness = new WidgetTestHarness<DataTableWidget>(
            w => { w.Store = "$store:Data"; w.Path = "people.csv"; w.MaxRows = 1; },
            services => services.AddSingleton<IDataTableSource>(new FakeSource { Result = people }));

        await harness.RunAsync(Token);

        Assert.Equal("1 column was tagged Confidential and masked: contact (known from this source).", Assert.Single(harness.Context.Reported).Message);
    }

    [Fact]
    public async Task Execute_OntologyAttachedOrConfidentialFloorOrNothingTagged_SaysNothing()
    {
        var email = new Table("people", [new TableColumn("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }], [["a@x.io"]]);
        var withOntology = new WidgetTestHarness<DataTableWidget>(
            w => { w.Store = "$store:Data"; w.Path = "people.csv"; w.Ontology = "$onto:People"; }, services => services.AddSingleton<IDataTableSource>(new FakeSource { Result = email }));
        var floored = new WidgetTestHarness<DataTableWidget>(
            w => { w.Store = "$store:Data"; w.Path = "people.csv"; w.Floor = Sensitivity.Confidential; }, services => services.AddSingleton<IDataTableSource>(new FakeSource { Result = email }));
        var plain = new WidgetTestHarness<DataTableWidget>(
            w => { w.Store = "$store:Data"; w.Path = "sales.csv"; }, services => services.AddSingleton<IDataTableSource>(new FakeSource()));

        await withOntology.RunAsync(Token);
        await floored.RunAsync(Token);
        await plain.RunAsync(Token);

        Assert.Empty(withOntology.Context.Reported);
        Assert.Empty(floored.Context.Reported);
        Assert.Empty(plain.Context.Reported);
    }

    [Fact]
    public async Task Execute_SensitivityFloor_GoesWithTheReadAndTheSource()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(
            w => { w.Connection = new CredentialRef("Invoices"); w.TableName = "customers"; w.Floor = Sensitivity.Confidential; },
            services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        Assert.Equal(Sensitivity.Confidential, source.Query!.Floor);
        Assert.Equal(Sensitivity.Confidential, harness.Output(w => w.Source)!.Floor);
    }

    [Fact]
    public void Widget_FloorRoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataTableWidget>(w => { w.Connection = new CredentialRef("Invoices"); w.TableName = "t"; w.Floor = Sensitivity.Internal; });

    [Fact]
    public async Task Execute_WithAnOntology_PassesItsName()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(
            w => { w.Connection = new CredentialRef("Invoices"); w.TableName = "customers"; w.Ontology = " $onto:Billing "; },
            services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        Assert.Equal("Billing", source.Query!.Ontology);
    }

    [Fact]
    public async Task Execute_CsvInAStore_PassesTheStoreAndPath()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(w => { w.Store = "$store:Data"; w.Path = "\\2026\\sales.csv"; }, services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        Assert.Equal(("Data", "2026/sales.csv"), (source.Query!.Store, source.Query.Path));
        Assert.True(source.Query.Connection.IsEmpty);
    }

    [Theory]
    [InlineData(" Orders ", "Orders", "book.xlsx#Orders")]
    [InlineData(" ", null, "book.xlsx")]
    public async Task Execute_Sheet_GoesWithTheReadAndTheSource(string sheet, string? asked, string table)
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(w => { w.Store = "$store:Data"; w.Path = "book.xlsx"; w.Sheet = sheet; }, services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);
        source.Query!.Report!(ValidationIssue.Warning(IssueCodes.CellsWithoutValue, "A2", "Save it."));

        Assert.Equal(asked, source.Query.Sheet);
        Assert.Equal(new TableSource("$store:Data", table), harness.Output(w => w.Source));
        Assert.Equal(IssueCodes.CellsWithoutValue, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_OnlySourceLinked_DescribesTheTableWithoutReadingIt()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(
            w => { w.Connection = new CredentialRef("Invoices"); w.TableName = "customers"; w.Ontology = "$onto:Billing"; },
            services => services.AddSingleton<IDataTableSource>(source));
        harness.Context.LinkedOutputs = new HashSet<string> { "source" };

        await harness.RunAsync(Token);

        Assert.Equal(new TableSource("Invoices", "customers", "Billing"), harness.Output(w => w.Source));
        Assert.Null(source.Query);
    }

    [Fact]
    public async Task Execute_CsvBothLinked_ReadsAndNamesTheFileAsTheSource()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(w => { w.Store = "$store:Data"; w.Path = "sales.csv"; }, services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        Assert.Equal(new TableSource("$store:Data", "sales.csv"), harness.Output(w => w.Source));
        Assert.NotNull(source.Query);
    }

    [Fact]
    public async Task Execute_QueryWithParameters_PassesTheValuesBesideTheText()
    {
        var source = new FakeSource();
        var harness = new WidgetTestHarness<DataTableWidget>(
            w =>
            {
                w.Connection = new CredentialRef("Invoices");
                w.Query = new QueryText("SELECT amount FROM Invoices WHERE client = @p1")
                {
                    Parameters = new Dictionary<string, object?> { ["p1"] = "x' OR 1=1 --" },
                };
            },
            services => services.AddSingleton<IDataTableSource>(source));

        await harness.RunAsync(Token);

        var query = source.Query!;
        Assert.Equal("SELECT amount FROM Invoices WHERE client = @p1", query.Sql);
        Assert.Equal("x' OR 1=1 --", Assert.Single(query.Parameters, pair => pair.Key == "p1").Value);

        // Q3: Source carries the statement and its values and names no table, so a link to it opens that result only.
        var linked = harness.Output(w => w.Source)!;
        Assert.Equal(("Invoices", null), (linked.Source, linked.Table));
        Assert.Equal("SELECT amount FROM Invoices WHERE client = @p1", linked.Query!.Text);
        Assert.Equal("x' OR 1=1 --", linked.Query.Parameters["p1"]);
    }

    [Fact]
    public void Descriptor_Query_IsAQueryProperty()
    {
        var property = NeuRail.Core.Descriptors.WidgetDescriptor.Create(typeof(DataTableWidget)).Properties.Single(p => p.Id == "query");

        Assert.Equal((QueryText.ValueType, Editors.Query), (property.ValueType, property.Editor));
    }

    [Fact]
    public void Validate_DatabaseWithSelect_IsFine() =>
        Assert.Empty(WidgetValidator.Validate(new DataTableWidget { Connection = new("Db"), Query = new QueryText("SELECT 1") }));

    [Fact]
    public void Validate_CsvFile_IsFine() =>
        Assert.Empty(WidgetValidator.Validate(new DataTableWidget { Store = "$store:Data", Path = "sales.csv" }));

    [Theory]
    [InlineData("book.XLSX")]
    [InlineData("$var:Book")]
    public void Validate_SheetOfAWorkbookOrAPathAVariableFills_IsFine(string path) =>
        Assert.Empty(WidgetValidator.Validate(new DataTableWidget { Store = "$store:Data", Path = path, Sheet = "Orders" }));

    [Fact]
    public void Widget_Sheet_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataTableWidget>(w => { w.Store = "$store:Data"; w.Path = "book.xlsx"; w.Sheet = "Orders #2"; });

    public static TheoryData<DataTableWidget, string, string> Problems => new()
    {
        { new DataTableWidget(), IssueCodes.RequiredPropertyMissing, "connection" },
        { new DataTableWidget { Connection = new("Db"), Store = "$store:Data" }, IssueCodes.InvalidPropertyValue, "connection" },
        { new DataTableWidget { Connection = new("Db") }, IssueCodes.RequiredPropertyMissing, "tableName" },
        { new DataTableWidget { Connection = new("Db"), TableName = "t", Query = new QueryText("SELECT 1") }, IssueCodes.InvalidPropertyValue, "tableName" },
        { new DataTableWidget { Store = "Data", Path = "a.csv" }, IssueCodes.InvalidPropertyValue, "store" },
        { new DataTableWidget { Store = "$store:Data" }, IssueCodes.RequiredPropertyMissing, "path" },
        { new DataTableWidget { Path = "a.csv" }, IssueCodes.RequiredPropertyMissing, "store" },
        { new DataTableWidget { Sheet = "Orders" }, IssueCodes.RequiredPropertyMissing, "store" },
        { new DataTableWidget { Store = "$store:Data", Path = "a.csv", Sheet = "Orders" }, IssueCodes.InvalidPropertyValue, "sheet" },
        { new DataTableWidget { Connection = new("Db"), TableName = "t", Sheet = "Orders" }, IssueCodes.InvalidPropertyValue, "connection" },
        { new DataTableWidget { Connection = new("Db"), Query = new QueryText("SELECT " + new string('a', DataTableQuery.MaxSqlLength)) }, IssueCodes.InvalidPropertyValue, "query" },
        { new DataTableWidget { Connection = new("Db"), TableName = "t", Name = "2 bad" }, IssueCodes.InvalidPropertyValue, "name" },
        { new DataTableWidget { Connection = new("Db"), TableName = "t", Ontology = "Billing" }, IssueCodes.InvalidPropertyValue, "ontology" },
        { new DataTableWidget { Connection = new("Db"), TableName = "t", Ontology = "$onto:A and $onto:B" }, IssueCodes.InvalidPropertyValue, "ontology" },
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void Validate_Problem_PointsToTheProperty(DataTableWidget widget, string code, string path) =>
        Assert.Contains(WidgetValidator.Validate(widget), issue => issue.Code == code && issue.Path == path);

    [Fact]
    public void Validate_CsvWithTableOrSelect_IsAnError() =>
        Assert.Contains(WidgetValidator.Validate(new DataTableWidget { Store = "$store:Data", Path = "a.csv", Query = new QueryText("SELECT 1") }), issue => issue.Path == "query");

    [Fact]
    public void Widget_Database_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataTableWidget>(w =>
        {
            w.Connection = new CredentialRef("Invoices");
            w.Query = new QueryText("SELECT client, amount\nFROM Invoices");
            w.MaxRows = 250;
            w.Name = "Bills";
            w.TimeoutSeconds = 12;
            w.Ontology = "$onto:Billing";
        });

    [Fact]
    public void Widget_Csv_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<DataTableWidget>(w =>
        {
            w.Store = "$store:Data";
            w.Path = "sales.csv";
            w.TableName = null;
        });

    private sealed class FakeSource : IDataTableSource
    {
        public DataTableQuery? Query { get; private set; }

        public Table Result { get; init; } = new("Invoices", [new TableColumn("amount", ColumnType.Number)], [[1m]]);

        public Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken)
        {
            Query = query;
            return Task.FromResult(Result);
        }
    }
}
