using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Numbers;

namespace NeuRail.Widgets.Tests.Numbers;

/// <summary>Calculate (R2.12): matches, groups, formulas, and errors that name the formula and the column.</summary>
public sealed class CalculateWidgetTests
{
    private static readonly DateTimeOffset March = new(2027, 3, 31, 0, 0, 0, TimeSpan.Zero);

    private static readonly Table Contracts = new(
        "Contracts",
        [new("client", ColumnType.Text), new("valueCad", ColumnType.Number), new("endDate", ColumnType.Date)],
        [["Acme", 500m, March], ["Globex", 300m, March], ["Initech", 100m, null]]);

    private static readonly Table Invoices = new(
        "Invoices",
        [new("client", ColumnType.Text), new("amount", ColumnType.Number)],
        [["acme ", 120.5m], ["Acme", 80m], ["Globex", 200m], ["Globex", null]]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_DemoStep9_MatchesGroupsAndComputes()
    {
        var harness = Harness(
            w =>
            {
                w.Matches = "Contracts.client = Invoices.client";
                w.GroupBy = "Contracts.client";
                w.Formulas = new() { ["Billed"] = "sum(Invoices.amount)", ["Remaining"] = "valueCad - Billed", ["Invoices"] = "count(amount)" };
            },
            ("Contracts", Contracts),
            ("Invoices", Invoices));

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal("Result", result.Name);
        Assert.Equal(
            [("client", ColumnType.Text), ("Billed", ColumnType.Number), ("Remaining", ColumnType.Number), ("Invoices", ColumnType.Number)],
            result.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal([["Acme", 200.5m, 299.5m, 2m], ["Globex", 200m, 100m, 1m]], result.Rows.Select(row => row.ToArray()));
    }

    [Fact]
    public async Task Execute_LeftMatch_KeepsRowsWithoutAMatch()
    {
        var harness = Harness(
            w =>
            {
                w.Matches = "Invoices.client = Contracts.client"; // either side may come first
                w.Join = JoinKind.Left;
                w.GroupBy = "Contracts.client";
                w.Formulas = new() { ["Billed"] = "sum(Invoices.amount)", ["Largest"] = "max(Invoices.amount)" };
            },
            ("Contracts", Contracts),
            ("Invoices", Invoices));

        await harness.RunAsync(Token);

        var initech = harness.Output(w => w.Result)!.Rows.Single(row => (string?)row[0] == "Initech");
        Assert.Equal(["Initech", 0m, null], initech);
    }

    [Fact]
    public async Task Execute_ArithmeticOnAnEmptyCell_GivesAnEmptyResult()
    {
        var harness = Harness(
            w => w.Formulas = new() { ["WithTax"] = "amount * 1.13", ["Less"] = "100 - amount", ["Negated"] = "-amount", ["Share"] = "amount / 2", ["Label"] = "client + amount" },
            ("Invoices", Invoices));

        await harness.RunAsync(Token);

        var globex = harness.Output(w => w.Result)!.Rows[3];
        Assert.Equal(["Globex", null, null, null, null, null, "Globex"], globex);
    }

    [Fact]
    public async Task Execute_RowFormulas_AddColumnsToEveryRow()
    {
        var harness = Harness(
            w => w.Formulas = new() { ["Year"] = "year(endDate)", ["Days"] = "days('2027-01-01', endDate)", ["Big"] = "valueCad >= 300" },
            ("Contracts", Contracts));

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal(["client", "valueCad", "endDate", "Year", "Days", "Big"], result.Columns.Select(column => column.Name));
        Assert.Equal(ColumnType.YesNo, result.Columns[5].Type);
        Assert.Equal(2027m, result.Rows[0][3]);
        Assert.Null(result.Rows[2][3]);
        Assert.Equal(false, result.Rows[2][5]);
    }

    [Fact]
    public async Task Execute_SharedColumnNames_ArePrefixedWithTheTable()
    {
        var harness = Harness(w => w.Matches = "Contracts.client = Invoices.client", ("Contracts", Contracts), ("Invoices", Invoices));

        await harness.RunAsync(Token);

        Assert.Equal(["Contracts_client", "valueCad", "endDate", "Invoices_client", "amount"], harness.Output(w => w.Result)!.Columns.Select(column => column.Name));
    }

    [Fact]
    public async Task Execute_UnnamedInput_UsesTheTableName()
    {
        var harness = new WidgetTestHarness<CalculateWidget>(w => { w.Formulas = new() { ["Double"] = "Contracts.valueCad * 2" }; w.Name = "Doubled"; })
            .WithInput(w => w.Tables, Contracts);

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal("Doubled", result.Name);
        Assert.Equal(1000m, result.Rows[0][3]);
    }

    [Theory]
    [InlineData("amount", "Formula Bad, in the group Acme: amount has several values in a group")]
    [InlineData("missing + 1", "Formula Bad, in the group Acme: The column missing doesn't exist here.")]
    [InlineData("Invoices.amount", "Formula Bad, in the group Acme: Invoices.amount has several values in a group")]
    public async Task Execute_FormulaError_NamesTheFormulaAndTheColumn(string formula, string expected)
    {
        var harness = Harness(
            w =>
            {
                w.Matches = "Contracts.client = Invoices.client";
                w.GroupBy = "Contracts.client";
                w.Formulas = new() { ["Bad"] = formula };
            },
            ("Contracts", Contracts),
            ("Invoices", Invoices));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
        // R7.12, DEC-157: a click on the failure opens the formulas.
        Assert.Equal("formulas", exception.Property);
    }

    [Fact]
    public async Task Execute_AmbiguousColumn_AsksForTheTable()
    {
        var harness = Harness(w => { w.Matches = "Contracts.client = Invoices.client"; w.GroupBy = "client"; }, ("Contracts", Contracts), ("Invoices", Invoices));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The column client is in Contracts and Invoices.", exception.Message);
    }

    [Theory]
    [InlineData(null, "Invoices isn't matched to Contracts.")]
    [InlineData("Contracts.client = Other.client", "needs one table already matched and one new table")]
    [InlineData("Contracts.nope = Invoices.client", "Contracts has no column nope.")]
    public async Task Execute_MatchProblem_SaysWhatToDo(string? matches, string expected)
    {
        var harness = Harness(w => w.Matches = matches, ("Contracts", Contracts), ("Invoices", Invoices));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.Property);
    }

    [Fact]
    public async Task Execute_TwoTablesWithOneName_IsAnError()
    {
        var harness = new WidgetTestHarness<CalculateWidget>().WithInput(w => w.Tables, Contracts).WithInput(w => w.Tables, Contracts);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("Two tables are named Contracts", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoTable_IsAnError() =>
        await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<CalculateWidget>().RunAsync(Token));

    [Fact]
    public async Task Execute_FormulaNamedLikeAColumn_IsAnError()
    {
        var harness = Harness(w => w.Formulas = new() { ["valueCad"] = "1" }, ("Contracts", Contracts));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("has the name of a column", exception.Message, StringComparison.Ordinal);
        Assert.Equal("formulas", exception.Property);
    }

    [Fact]
    public async Task Execute_OverTheBudget_StopsBeforeEvaluating()
    {
        var rows = Enumerable.Range(0, TableLimits.MaxRows).Select(i => (IReadOnlyList<object?>)[(decimal)i]).ToList();
        var big = new Table("Big", [new("n", ColumnType.Number)], rows);
        var formulas = Enumerable.Range(0, 21).ToDictionary(i => $"f{i}", _ => "n");
        var harness = Harness(w => w.Formulas = formulas, ("Big", big));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("evaluates at most", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_MixedFormulaTypes_BecomeText()
    {
        var harness = Harness(w => w.Formulas = new() { ["Mixed"] = "if(valueCad > 400, 'big', valueCad)" }, ("Contracts", Contracts));

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal(ColumnType.Text, result.Columns[3].Type);
        Assert.Equal(["big", "300", "100"], result.Rows.Select(row => row[3]));
    }

    [Fact]
    public void Validate_GoodSettings_HasNoIssue() =>
        Assert.Empty(new CalculateWidget
        {
            Matches = "A.x = B.y\n\nB.z = C.z",
            GroupBy = "A.x, y",
            Formulas = new() { ["Total"] = "sum(B.amount)", ["Share"] = "Total / 2" },
            Name = "Summary",
        }.Validate());

    [Theory]
    [InlineData("matches", "A.x == B.y")]
    [InlineData("matches", "A.x = A.y")]
    [InlineData("matches", "x = y")]
    [InlineData("groupBy", "a.b.c")]
    [InlineData("formulas", "1 +")]
    [InlineData("formulas", "eval(x)")]
    [InlineData("formulas", " ")]
    [InlineData("name", null)]
    public void Validate_Problem_IsAFormulaError(string path, string? text)
    {
        var widget = path switch
        {
            "matches" => new CalculateWidget { Matches = text },
            "groupBy" => new CalculateWidget { GroupBy = text },
            "formulas" => new CalculateWidget { Formulas = new() { ["Total"] = text! } },
            _ => new CalculateWidget { Name = "1x" },
        };

        var issue = Assert.Single(widget.Validate());

        Assert.Equal((IssueCodes.InvalidFormula, path), (issue.Code, issue.Path));
    }

    [Fact]
    public void Validate_BadColumnNameAndTooMany_AreErrors()
    {
        var formulas = Enumerable.Range(0, CalculateWidget.MaxFormulas + 1).ToDictionary(i => $"f{i}", _ => "1");
        formulas["bad name"] = "1";
        var matches = string.Join('\n', Enumerable.Range(0, CalculateWidget.MaxMatches + 1).Select(i => $"A{i}.x = B{i}.x"));

        var issues = new CalculateWidget { Formulas = formulas, Matches = matches }.Validate().ToList();

        Assert.Contains(issues, issue => issue.Message.Contains("at most", StringComparison.Ordinal) && issue.Path == "formulas");
        Assert.Contains(issues, issue => issue.Message.Contains("\"bad name\"", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Path == "matches");
    }

    [Fact]
    public void Widget_WithSettings_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<CalculateWidget>(w =>
        {
            w.Matches = "Contracts.client = Invoices.client";
            w.Join = JoinKind.Left;
            w.GroupBy = "Contracts.client";
            w.Formulas = new() { ["Billed"] = "sum(Invoices.amount)", ["Remaining"] = "valueCad - Billed" };
            w.Name = "Summary";
        });

    [Fact]
    public async Task Execute_KeepsLabels_AndAFormulaOverAConfidentialColumnIsConfidential()
    {
        var people = new Table(
            "People",
            [new("name", ColumnType.Text), new("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new("amount", ColumnType.Number)],
            [["Ana", "ana@x.io", 2m]]);
        var harness = Harness(w => w.Formulas = new() { ["Contact"] = "concat(name, email)", ["Twice"] = "amount * 2" }, ("People", people));

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal([null, Sensitivity.Confidential, null, Sensitivity.Confidential, null], result.Columns.Select(column => column.Sensitivity));
    }

    private static WidgetTestHarness<CalculateWidget> Harness(Action<CalculateWidget> configure, params (string Name, Table Table)[] tables)
    {
        var harness = new WidgetTestHarness<CalculateWidget>(configure);
        foreach (var (name, table) in tables)
        {
            harness.WithInput(w => w.Tables, name, table);
        }

        return harness;
    }
}
