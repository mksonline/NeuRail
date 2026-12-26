using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Numbers;

namespace NeuRail.Widgets.Tests.Numbers;

/// <summary>Calculate's Keep rows where (R10.20): the rows are kept before they are grouped, and a condition that isn't one is said.</summary>
public sealed class CalculateWhereTests
{
    private static readonly Table Bonuses = new(
        "Bonuses",
        [new("dept", ColumnType.Text), new("year", ColumnType.Number), new("amount", ColumnType.Number), new("note", ColumnType.Text)],
        [["Sales", 2025m, 100m, "true"], ["Sales", 2026m, 300m, "false"], ["Pay", 2026m, 50m, null], ["Pay", 2026m, 0m, "true"], ["Lab", 2025m, 70m, "true"]]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WidgetTestHarness<CalculateWidget> Harness(Action<CalculateWidget> configure, Table? table = null) =>
        new WidgetTestHarness<CalculateWidget>(configure).WithInput(w => w.Tables, "Bonuses", table ?? Bonuses);

    [Fact]
    public async Task Execute_WhereWithGroups_KeepsTheRowsBeforeGrouping()
    {
        var harness = Harness(w =>
        {
            w.Where = "year = 2026 and amount > 0";
            w.GroupBy = "dept";
            w.Formulas = new() { ["Total"] = "sum(amount)", ["Rows"] = "count(amount)" };
        });

        await harness.RunAsync(Token);

        // Lab has no row of 2026, so it has no group; Pay's row of 0 isn't counted.
        Assert.Equal([["Sales", 300m, 1m], ["Pay", 50m, 1m]], harness.Output(w => w.Result)!.Rows.Select(row => row.ToArray()));
    }

    [Fact]
    public async Task Execute_WhereWithoutGroups_KeepsTheRows()
    {
        var harness = Harness(w =>
        {
            w.Where = "dept = \"Sales\"";
            w.Formulas = new() { ["Double"] = "amount * 2" };
        });

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal([200m, 600m], result.Rows.Select(row => row[result.IndexOf("Double")]));
    }

    [Fact]
    public async Task Execute_WhereGivesTextOrNothing_ReadsTrueAndFalse()
    {
        // "true" and "false" as text count; an empty value keeps nothing.
        var harness = Harness(w =>
        {
            w.Where = "note";
            w.Formulas = new() { ["Same"] = "amount" };
        });

        await harness.RunAsync(Token);

        Assert.Equal([100m, 0m, 70m], harness.Output(w => w.Result)!.Rows.Select(row => row[^1]));
    }

    [Fact]
    public async Task Execute_WhereKeepsNoRow_GivesAnEmptyTable()
    {
        var harness = Harness(w =>
        {
            w.Where = "year = 1999";
            w.GroupBy = "dept";
            w.Formulas = new() { ["Total"] = "sum(amount)" };
        });

        await harness.RunAsync(Token);

        Assert.Empty(harness.Output(w => w.Result)!.Rows);
    }

    [Fact]
    public async Task Execute_WhereIsNoCondition_FailsWithoutTheValue()
    {
        var harness = Harness(w =>
        {
            w.Where = "amount";
            w.Formulas = new() { ["Same"] = "amount" };
        });

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("Keep rows where gives a value in row 1 that isn't true or false.", exception.Message);
        Assert.Equal(Calculation.WhereProperty, exception.Property);
        Assert.DoesNotContain("100", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_WhereNamesNoColumn_FailsAndNamesTheRow()
    {
        var harness = Harness(w =>
        {
            w.Where = "missing > 1";
            w.Formulas = new() { ["Same"] = "amount" };
        });

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.StartsWith("Keep rows where, in row 1:", exception.Message, StringComparison.Ordinal);
        Assert.Equal(Calculation.WhereProperty, exception.Property);
    }

    [Fact]
    public async Task Execute_WhereReadsAConfidentialColumn_MakesTheTotalsConfidential()
    {
        var pay = new Table(
            "Bonuses",
            [new("dept", ColumnType.Text), new("amount", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }],
            [["Sales", 100m], ["Sales", 300m], ["Pay", 50m]]);
        var harness = Harness(
            w =>
            {
                w.Where = "amount > 60";
                w.GroupBy = "dept";
                w.Formulas = new() { ["Rows"] = "count(dept)" };
            },
            pay);

        await harness.RunAsync(Token);

        // How many rows are over an amount says something of the amounts.
        var result = harness.Output(w => w.Result)!;
        Assert.Equal(Sensitivity.Confidential, result.Columns[result.IndexOf("Rows")].Sensitivity);

        // Which groups are left says something of them too: "the departments with an amount over 60".
        Assert.Equal(Sensitivity.Confidential, result.Columns[result.IndexOf("dept")].Sensitivity);
    }

    [Fact]
    public async Task Execute_FormulaReadsAConfidentialFormula_IsConfidentialToo()
    {
        var pay = new Table(
            "Bonuses",
            [new("dept", ColumnType.Text), new("amount", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }],
            [["Sales", 100m], ["Sales", 300m], ["Pay", 50m]]);
        var harness = Harness(
            w =>
            {
                w.GroupBy = "dept";
                w.Formulas = new() { ["Top"] = "max(amount)", ["Same"] = "Top + 0", ["Again"] = "Same * 1", ["Rows"] = "count(dept)" };
            },
            pay);

        await harness.RunAsync(Token);

        // "Same" names no column of the table, but it is the amount all the same.
        var result = harness.Output(w => w.Result)!;
        Assert.Equal(
            (Sensitivity.Confidential, Sensitivity.Confidential, Sensitivity.Confidential, null),
            (result.Columns[result.IndexOf("Top")].Sensitivity, result.Columns[result.IndexOf("Same")].Sensitivity, result.Columns[result.IndexOf("Again")].Sensitivity, result.Columns[result.IndexOf("Rows")].Sensitivity));
    }

    [Fact]
    public async Task Execute_WhereReadsNoConfidentialColumn_LeavesTheGroupAsItWas()
    {
        var pay = new Table(
            "Bonuses",
            [new("dept", ColumnType.Text), new("amount", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }],
            [["Sales", 100m], ["Sales", 300m], ["Pay", 50m]]);
        var harness = Harness(
            w =>
            {
                w.Where = "dept = 'Sales'";
                w.GroupBy = "dept";
                w.Formulas = new() { ["Rows"] = "count(dept)", ["Total"] = "sum(amount)" };
            },
            pay);

        await harness.RunAsync(Token);

        var result = harness.Output(w => w.Result)!;
        Assert.Equal((null, null, Sensitivity.Confidential), (result.Columns[result.IndexOf("dept")].Sensitivity, result.Columns[result.IndexOf("Rows")].Sensitivity, result.Columns[result.IndexOf("Total")].Sensitivity));
    }

    [Theory]
    [InlineData("year = 2026 and amount > 0", "year = 2026 && amount > 0")]
    [InlineData("a OR not b", "a || ! b")]
    [InlineData("dept <> 'R and D' and x<>1", "dept != 'R and D' && x!=1")]
    [InlineData("note = \"or", "note = \"or")]
    [InlineData("android > 1 && Orders.or_id = 2", "android > 1 && Orders.or_id = 2")]
    public void Condition_WordsPeopleWrite_BecomeTheFormulasOwn(string written, string formula) =>
        Assert.Equal(formula, Calculation.Condition(written));

    [Fact]
    public async Task Execute_WhereWithOrAndNot_KeepsTheRows()
    {
        var harness = Harness(w =>
        {
            w.Where = "(dept = 'Lab' or dept = 'Pay') and not (amount = 0)";
            w.Formulas = new() { ["Same"] = "amount" };
        });

        await harness.RunAsync(Token);

        Assert.Equal([50m, 70m], harness.Output(w => w.Result)!.Rows.Select(row => row[^1]));
    }

    [Theory]
    [InlineData("amount >")]
    [InlineData("eval(amount)")]
    public void Validate_BadWhere_IsAFormulaErrorOnWhere(string where)
    {
        var issue = Assert.Single(new CalculateWidget { Where = where, Formulas = new() { ["Total"] = "1" } }.Validate());

        Assert.Equal((IssueCodes.InvalidFormula, Calculation.WhereProperty), (issue.Code, issue.Path));
        Assert.StartsWith("Keep rows where:", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_GoodWhere_HasNoIssue() =>
        Assert.Empty(new CalculateWidget { Where = "year = 2026 and amount > 0", Formulas = new() { ["Total"] = "sum(amount)" } }.Validate());

    [Fact]
    public void Widget_WithWhere_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<CalculateWidget>(w =>
        {
            w.Where = "year = 2026 and amount > 0";
            w.GroupBy = "dept";
            w.Formulas = new() { ["Total"] = "sum(amount)" };
        });
}
