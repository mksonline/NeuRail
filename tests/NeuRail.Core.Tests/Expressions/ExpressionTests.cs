using NeuRail.Core.Expressions;

namespace NeuRail.Core.Tests.Expressions;

/// <summary>The sandboxed expression language (R1.45, DEC-046): what it computes, and what it refuses.</summary>
public sealed class ExpressionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 14, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("2 ^ 3 ^ 2", "512")]
    [InlineData("-2 ^ 2", "-4")]
    [InlineData("10 / 4", "2.5")]
    [InlineData("10 % 4", "2")]
    [InlineData("1.50 + 1", "2.5")]
    [InlineData("'a' + 1", "a1")]
    [InlineData("'2' + 3", "5")]
    [InlineData("1 = 1 && 2 != 3", "true")]
    [InlineData("!(1 > 2) || false", "true")]
    [InlineData("3 >= 3 ? 'yes' : 'no'", "yes")]
    [InlineData("'b' > 'a'", "true")]
    [InlineData("round(2.345, 2)", "2.35")]
    [InlineData("round(2.5)", "3")]
    [InlineData("abs(-3) + ceiling(1.2) + floor(1.8)", "6")]
    [InlineData("sqrt(16) + pow(2, 3)", "12")]
    [InlineData("sum(1, 2, 3) + avg(2, 4) + min(5, 1) + max(5, 1)", "15")]
    [InlineData("count(1, 2, 3)", "3")]
    [InlineData("len('hello')", "5")]
    [InlineData("upper('ab') + lower('CD') + trim('  e  ')", "ABcde")]
    [InlineData("concat('a', 1, true)", "a1true")]
    [InlineData("contains('Hello', 'ELL')", "true")]
    [InlineData("coalesce(null, 'second')", "second")]
    [InlineData("if(1 < 2, 'small', 1 / 0)", "small")]
    [InlineData("format(1234.5, '0.00')", "1234.50")]
    [InlineData("format(today(), 'yyyy-MM-dd')", "2026-12-10")]
    [InlineData("now() > today()", "true")]
    [InlineData("null", "")]
    public void Evaluate_ValidExpression_ComputesTheValue(string text, string expected)
    {
        var value = Expression.Parse(text).Evaluate(new Scope());

        Assert.Equal(expected, ExpressionValues.ToText(value));
    }

    [Fact]
    public void Evaluate_Variables_ReadsThemAsTheScopeTypesThem()
    {
        var scope = new Scope { Variables = { ["Price"] = 12.5m, ["Name"] = "Ada", ["Items"] = new[] { 1, 2, 3 } } };

        Assert.Equal("Ada: 25", ExpressionValues.ToText(Expression.Parse("$var:Name + ': ' + $var:Price * 2").Evaluate(scope)));
        Assert.Equal("6", ExpressionValues.ToText(Expression.Parse("sum($var:Items)").Evaluate(scope)));
        Assert.Equal("1, 2, 3", ExpressionValues.ToText(Expression.Parse("$var:Items").Evaluate(scope)));
    }

    [Fact]
    public void Evaluate_StepAndLoopValues_ReadsThemFromTheScope()
    {
        var scope = new Scope { Steps = { [("Summary", "words")] = 120 }, Loop = { ["index"] = 2 } };

        Assert.Equal("true", ExpressionValues.ToText(Expression.Parse("steps.Summary.words > 100 && index = 2").Evaluate(scope)));
    }

    [Fact]
    public void Variables_Expression_ListsEachVariableOnce()
    {
        var expression = Expression.Parse("$var:A + $var:B * $var:A");

        Assert.Equal(["A", "B"], expression.Variables());
        Assert.Equal("$var:A + $var:B * $var:A", expression.ToString());
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("1 +", "ends with an operator")]
    [InlineData("(1 + 2", "isn't closed")]
    [InlineData("'open", "isn't closed")]
    [InlineData("1 2", null)]
    [InlineData("$api:Key", "can't read API keys")]
    [InlineData("$store:Docs", "can't read document stores")]
    [InlineData("$var:", "needs a variable name")]
    [InlineData("eval('1')", "isn't a function")]
    [InlineData("System.IO.File", "isn't a name expressions know")]
    [InlineData("steps.Summary", "steps.<widget label>.<field>")]
    [InlineData("1 ; 2", "operator is missing before ;")]
    [InlineData("; 2", "isn't allowed")]
    [InlineData("1.2.3", "isn't a number")]
    public void Parse_InvalidExpression_ThrowsAReadableMessage(string text, string? message)
    {
        var exception = Assert.Throws<ExpressionException>(() => Expression.Parse(text));

        if (message is not null)
        {
            Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Parse_TooLong_Throws() =>
        Assert.Throws<ExpressionException>(() => Expression.Parse(new string('1', ExpressionLanguage.MaxLength + 1)));

    [Fact]
    public void Parse_NestedTooDeep_ThrowsInsteadOfOverflowingTheStack() =>
        Assert.Throws<ExpressionException>(() => Expression.Parse(new string('(', 500) + "1" + new string(')', 500)));

    [Theory]
    [InlineData("1 / 0", "divides by zero")]
    [InlineData("1 % 0", "divides by zero")]
    [InlineData("sqrt(-1)", "0 or more")]
    [InlineData("round(1, 11)", "from 0 to 10")]
    [InlineData("round(1, 1.5)", "from 0 to 10")]
    [InlineData("79228162514264337593543950335 * 2", "too large")]
    [InlineData("pow(10, 400)", "too large")]
    [InlineData("1 + true", "adds numbers or joins text")]
    [InlineData("1 && true", "needs true or false")]
    [InlineData("'yes' ? 1 : 2", "true or false")]
    [InlineData("1 < 'a'", "compares")]
    [InlineData("avg()", "at least one number")]
    [InlineData("abs(1, 2)", null)]
    [InlineData("format(1, '" + "00000000000000000000000000000000000000000000000000000" + "')", "50 characters")]
    [InlineData("$var:Missing", "doesn't exist")]
    [InlineData("steps.Nobody.text", "has no value")]
    [InlineData("item", "only has a value inside a loop")]
    public void Evaluate_Refused_ThrowsAReadableMessage(string text, string? message)
    {
        var exception = Assert.Throws<ExpressionException>(() => Expression.Parse(text).Evaluate(new Scope()));

        if (message is not null)
        {
            Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Evaluate_TextGrowingPastTheLimit_Throws()
    {
        var scope = new Scope { Variables = { ["Big"] = new string('x', 600) } };
        var limits = ExpressionLimits.Default with { MaxTextLength = 1000 };

        var exception = Assert.Throws<ExpressionException>(() => Expression.Parse("$var:Big + $var:Big").Evaluate(scope, limits));

        Assert.Contains("longer than 1000", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Evaluate_TooManyOperations_Throws()
    {
        var text = string.Join(" + ", Enumerable.Repeat("1", 200));
        var limits = ExpressionLimits.Default with { MaxOperations = 50 };

        var exception = Assert.Throws<ExpressionException>(() => Expression.Parse(text).Evaluate(new Scope(), limits));

        Assert.Contains("more than 50 steps", exception.Message, StringComparison.Ordinal);
    }

    private sealed class Scope : IExpressionScope
    {
        public Dictionary<string, object?> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<(string Step, string Field), object?> Steps { get; } = [];

        public Dictionary<string, object?> Loop { get; } = [];

        public DateTimeOffset Now => ExpressionTests.Now;

        public bool TryGetVariable(string name, out object? value) => Variables.TryGetValue(name, out value);

        public bool TryGetStep(string step, string field, out object? value) => Steps.TryGetValue((step, field), out value);

        public bool TryGetLoopValue(string name, out object? value) => Loop.TryGetValue(name, out value);
    }
}
