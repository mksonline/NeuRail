using NeuRail.Core.Expressions;

namespace NeuRail.Core.Tests.Expressions;

/// <summary>Q8: one parser for the editor's check and the engine, column references and the date functions.</summary>
public sealed class ExpressionAnalysisTests
{
    [Fact]
    public void Analyze_ValidExpression_ListsTheNamesItUses()
    {
        var analysis = Expression.Analyze("round($var:Price * 2, 1) + len(steps.Summary.text) + $var:price + steps.summary.words");

        Assert.True(analysis.IsValid);
        Assert.Equal(["Price"], analysis.Variables);
        Assert.Equal(["Summary"], analysis.Steps);
        Assert.Equal(["round", "len"], analysis.Functions);
        Assert.Empty(analysis.Columns);
    }

    [Fact]
    public void Analyze_NameProblems_AreAllCollectedWithTheirPositions()
    {
        var analysis = Expression.Analyze("a + eval(1) + $api:Key");

        Assert.False(analysis.IsValid);
        Assert.Collection(
            analysis.Problems,
            problem => Assert.Equal((0, true), (problem.Position, problem.Message.Contains("a isn't a name", StringComparison.Ordinal))),
            problem => Assert.Equal((4, true), (problem.Position, problem.Message.Contains("eval isn't a function", StringComparison.Ordinal))),
            problem => Assert.Equal((14, true), (problem.Position, problem.Message.Contains("can't read API keys", StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData("1 +", 3)]
    [InlineData("1 2", 2)]
    [InlineData("(1", 2)]
    [InlineData("'open", 0)]
    public void Analyze_SyntaxProblem_EndsTheReadingWithItsPosition(string text, int position)
    {
        var problem = Assert.Single(Expression.Analyze(text).Problems);

        Assert.Equal(position, problem.Position);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Analyze_Empty_IsAProblem(string text) =>
        Assert.Equal("The expression is empty.", Assert.Single(Expression.Analyze(text).Problems).Message);

    [Fact]
    public void Analyze_TooLong_IsAProblem() =>
        Assert.Contains("characters", Assert.Single(Expression.Analyze(new string('1', ExpressionLanguage.MaxLength + 1)).Problems).Message, StringComparison.Ordinal);

    [Fact]
    public void Analyze_AgreesWithParse()
    {
        foreach (var text in new[] { "1 + 2", "max(1,", "x", "$var:A ? 1 : 2", "steps.a", "1 # 2", "a.b" })
        {
            var parses = true;
            try
            {
                Expression.Parse(text);
            }
            catch (ExpressionException)
            {
                parses = false;
            }

            Assert.Equal(parses, Expression.Analyze(text).IsValid);
        }
    }

    [Fact]
    public void Columns_OnlyWithTheOption()
    {
        Assert.Throws<ExpressionException>(() => Expression.Parse("amount * 2"));

        var analysis = Expression.Analyze("valueCad - sum(Invoices.amount) + valueCad", ExpressionOptions.Columns);

        Assert.True(analysis.IsValid);
        Assert.Equal(["valueCad", "Invoices.amount"], analysis.Columns);
    }

    [Fact]
    public void Columns_AreReadFromTheScope()
    {
        var scope = new RowScope { ["amount"] = 4, ["Invoices.amount"] = 10m };

        Assert.Equal(14m, Expression.Parse("amount + Invoices.amount", ExpressionOptions.Columns).Evaluate(scope));
    }

    [Theory]
    [InlineData("missing", "The column missing doesn't exist here.")]
    [InlineData("T.missing", "The column T.missing doesn't exist here.")]
    public void Columns_Missing_SayWhich(string text, string message) =>
        Assert.Equal(message, Assert.Throws<ExpressionException>(() => Expression.Parse(text, ExpressionOptions.Columns).Evaluate(new RowScope())).Message);

    [Fact]
    public void Columns_ThreeParts_AreNotAColumn() =>
        Assert.Contains("isn't a column", Assert.Single(Expression.Analyze("a.b.c", ExpressionOptions.Columns).Problems).Message, StringComparison.Ordinal);

    [Fact]
    public void Columns_DefaultScope_HasNone() =>
        Assert.Throws<ExpressionException>(() => Expression.Parse("a", ExpressionOptions.Columns).Evaluate(new EmptyScope()));

    [Theory]
    [InlineData("year(end)", "2027")]
    [InlineData("month(end)", "3")]
    [InlineData("day(end)", "31")]
    [InlineData("days(start, end)", "89")]
    [InlineData("year('2026-12-17')", "2026")]
    [InlineData("year(none)", "")]
    [InlineData("days(none, end)", "")]
    public void DateFunctions_ReadDatesAndIsoText(string text, string expected)
    {
        var scope = new RowScope
        {
            ["end"] = new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero),
            ["start"] = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            ["none"] = null,
        };

        Assert.Equal(expected, ExpressionValues.ToText(Expression.Parse(text, ExpressionOptions.Columns).Evaluate(scope)));
    }

    [Fact]
    public void DateFunctions_NotADate_Throw() =>
        Assert.Contains("needs a date", Assert.Throws<ExpressionException>(() => Expression.Parse("year('soon')").Evaluate(new EmptyScope())).Message, StringComparison.Ordinal);

    [Fact]
    public void Analyze_NullText_Throws() => Assert.Throws<ArgumentNullException>(() => Expression.Analyze(null!));

    private sealed class RowScope : Dictionary<string, object?>, IExpressionScope
    {
        public RowScope()
            : base(StringComparer.OrdinalIgnoreCase)
        {
        }

        public bool TryGetVariable(string name, out object? value) => (value = null) is not null;

        public bool TryGetStep(string step, string field, out object? value) => (value = null) is not null;

        public bool TryGetColumn(string? table, string column, out object? value) =>
            TryGetValue(table is null ? column : $"{table}.{column}", out value);
    }

    private sealed class EmptyScope : IExpressionScope
    {
        public bool TryGetVariable(string name, out object? value) => (value = null) is not null;

        public bool TryGetStep(string step, string field, out object? value) => (value = null) is not null;
    }
}
