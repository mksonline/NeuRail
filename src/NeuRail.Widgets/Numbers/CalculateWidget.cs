using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Expressions;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Numbers;

/// <summary>
/// Works on tables like a spreadsheet (R2.12): it matches named tables on a column ("match A.x to B.y", inner or left),
/// groups the rows, and adds columns from formulas in the expression language, with sum, count, avg, min and max over a
/// group. Formulas are evaluated in the expression sandbox (M6): they read only the rows' columns and the earlier
/// formulas. Errors name the formula and the column.
/// </summary>
[Widget(TypeId, "Calculate", WidgetCategories.Gather, Icon = "Calculate", Keywords = "formula, join, group, sum, aggregate, lookup",
    Description = "Matches tables on a column, groups rows and adds columns from formulas, like a spreadsheet.")]
public sealed class CalculateWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.calculate";

    /// <summary>The most formulas.</summary>
    public const int MaxFormulas = 50;

    /// <summary>The most matches.</summary>
    public const int MaxMatches = 10;

    /// <summary>The tables, each known by its input's name, or else by its own name.</summary>
    [Input("Tables", Multiple = true, Description = "One or more tables. Formulas name them as their input's name, or the table's own name: Invoices.amount.")]
    public Input<Table> Tables { get; } = new();

    /// <summary>The result.</summary>
    [Output("Table", Description = "The matched, grouped rows with the formulas' columns.")]
    public Output<Table> Result { get; } = new();

    /// <summary>The matches, one per line, as <c>Contracts.client = Invoices.client</c>.</summary>
    [Property("Match", Editor = Editors.MultilineText, Placeholder = "e.g. Contracts.client = Invoices.client",
        Description = "One match per line: a column of a table already in, = a column of the next table. Needed when there are several tables.")]
    public string? Matches { get; set; }

    /// <summary>Whether rows of the first table without a match stay (left) or go (inner).</summary>
    [Property("Rows without a match", Description = "Keep them with empty cells (left match), or drop them (inner match).")]
    public JoinKind Join { get; set; } = JoinKind.Inner;

    /// <summary>The condition a row must meet to be kept (R10.20); empty keeps every row.</summary>
    [Property("Keep rows where", Placeholder = "e.g. year = 2026 and amount > 0",
        Description = "A condition on a row, written as a formula; join two with and, or. Only the rows it is true for are kept, before they are grouped. Empty: every row.")]
    public string? Where { get; set; }

    /// <summary>The columns to group by, separated by commas.</summary>
    [Property("Group by", Placeholder = "e.g. client", Description = "Columns separated by commas. Each group becomes one row; formulas then use sum, count, avg, min or max over it.")]
    public string? GroupBy { get; set; }

    /// <summary>The formulas, by the name of the column each adds, in order.</summary>
    [Property("Formulas", Editor = Editors.KeyValue,
        Description = "A new column per line: its name, and a formula such as sum(Invoices.amount) or valueCad - Billed. A formula may use the ones above it.")]
    public Dictionary<string, string> Formulas { get; set; } = [];

    /// <summary>The result table's name.</summary>
    [Property("Table name", Group = PropertyGroup.Advanced, Placeholder = "Result", Description = "The result's name, for formulas further on.")]
    public string? Name { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (Formulas.Count > MaxFormulas)
        {
            yield return Invalid($"Calculate takes at most {MaxFormulas} formulas.", "Split the work over two Calculate widgets.", "formulas");
        }

        foreach (var (column, formula) in Formulas)
        {
            if (!ReferenceNames.IsValid(column))
            {
                yield return Invalid($"\"{column}\" can't name a column.", ReferenceNames.Rule, "formulas");
            }
            else if (string.IsNullOrWhiteSpace(formula))
            {
                yield return Invalid($"The formula for {column} is empty.", "Write a formula, such as sum(Invoices.amount).", "formulas");
            }
            else if (Expression.Analyze(formula, ExpressionOptions.Columns).Problems is [var problem, ..])
            {
                yield return Invalid($"Formula {column}: {problem.Message}", "Correct the formula.", "formulas");
            }
        }

        var matches = Lines(Matches).ToList();
        if (matches.Count > MaxMatches)
        {
            yield return Invalid($"Calculate takes at most {MaxMatches} matches.", "Match fewer tables in one widget.", "matches");
        }

        foreach (var line in matches)
        {
            if (Calculation.ParseMatch(line) is null)
            {
                yield return Invalid($"\"{line}\" isn't a match.", "Write it as Table.column = Other.column, for example Contracts.client = Invoices.client.", "matches");
            }
        }

        if (!string.IsNullOrWhiteSpace(Where) && Expression.Analyze(Calculation.Condition(Where), ExpressionOptions.Columns).Problems is [var wrong, ..])
        {
            yield return Invalid($"Keep rows where: {wrong.Message}", "Correct the condition, such as amount > 0.", Calculation.WhereProperty);
        }

        foreach (var key in Keys(GroupBy))
        {
            if (Calculation.ParseColumn(key) is null)
            {
                yield return Invalid($"\"{key}\" isn't a column to group by.", "Write a column as name or Table.name, separated by commas.", "groupBy");
            }
        }

        if (!string.IsNullOrWhiteSpace(Name) && !ReferenceNames.IsValid(Name.Trim()))
        {
            yield return Invalid("The table name is what formulas write, as in Result.total.", ReferenceNames.Rule, "name");
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var named = context.GetNamed(Tables);
        var all = context.GetAll(Tables);
        var tables = named.Select(pair => (pair.Key, pair.Value)).ToList();
        tables.AddRange(all.Where(table => !named.Any(pair => ReferenceEquals(pair.Value, table))).Select(table => (table.Name, table)));
        if (tables.Count == 0)
        {
            throw new WidgetException("Calculate has no table.", "Link a table to its Tables input, such as Data Table's.");
        }

        var calculation = new Calculation(
            tables,
            [.. Lines(Matches).Select(line => Calculation.ParseMatch(line)!.Value)],
            Join,
            [.. Keys(GroupBy).Select(key => Calculation.ParseColumn(key)!.Value)],
            [.. Formulas.Select(pair => (pair.Key, pair.Value))],
            cancellationToken,
            Where);
        context.Set(Result, calculation.Run(string.IsNullOrWhiteSpace(Name) ? "Result" : Name.Trim()));
        return Task.CompletedTask;
    }

    private static IEnumerable<string> Lines(string? text) =>
        (text ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static IEnumerable<string> Keys(string? text) =>
        (text ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static ValidationIssue Invalid(string message, string recommendation, string path) =>
        ValidationIssue.Error(IssueCodes.InvalidFormula, message, recommendation).AtPath(path);
}

/// <summary>How Calculate treats rows of the tables already in that find no match in the next table.</summary>
public enum JoinKind
{
    /// <summary>Drop them (an inner match).</summary>
    Inner,

    /// <summary>Keep them, with the next table's cells empty (a left match).</summary>
    Left,
}
