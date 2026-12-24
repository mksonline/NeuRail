using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Expression field's check while typing (R1.49): syntax and names, never <c>$api:</c> or <c>$store:</c>.</summary>
public sealed class ExpressionCheckTests
{
    private static readonly WorkspaceNames Names = WorkspaceNames.Of(["Price", "Count"], ["OpenAIKey"], ["Docs"]);
    private static readonly string[] Steps = ["Summary", "llm"];
    private static readonly PropertyDescriptor Field = new() { Id = "condition", Label = "Condition", Editor = Editors.Expression, ValueType = "string", Required = false, Group = PropertyGroup.Basic };

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1 + 2 * 3")]
    [InlineData("round($var:Price * 1.2, 2)")]
    [InlineData("-$var:price + .5")]
    [InlineData("if($var:Count >= 10 && !(index == 0), 'many', \"few\")")]
    [InlineData("steps.Summary.text != null")]
    [InlineData("max(item.total, round) % 3 ^ 2")]
    [InlineData("now()")]
    [InlineData("$var:Count > 1 ? 'yes' : 'no'")]
    [InlineData("LEN(steps.llm.response) <= 280 || true")]
    public void Check_ValidExpression_HasNoProblems(string expression)
    {
        Assert.Empty(Check(expression, Names, Steps));
    }

    [Theory]
    [InlineData("1 +", "ends with an operator")]
    [InlineData("(1 + 2", "isn't closed")]
    [InlineData("1 + 2)", "has no matching (")]
    [InlineData("1 2", "An operator is missing before 2")]
    [InlineData("* 2", "needs a value before it")]
    [InlineData("max(1, )", "A value is missing before )")]
    [InlineData("max(, 1)", "A value is missing before the comma")]
    [InlineData("1, 2", "A comma only separates")]
    [InlineData("'open", "isn't closed")]
    [InlineData("1 # 2", "# isn't allowed")]
    [InlineData("eval('x')", "eval isn't a function")]
    [InlineData("2 max(1)", "An operator is missing before max")]
    [InlineData("2 (1)", "An operator is missing before (")]
    [InlineData("price * 2", "Write a variable as $var:price")]
    [InlineData("steps.Summary", "write steps.<widget label>.<field>")]
    [InlineData("steps.Missing.text", "no widget on the canvas has the label or id Missing")]
    [InlineData("$api:OpenAIKey", "can't read API keys")]
    [InlineData("$store:Docs", "can't read document stores")]
    [InlineData("$var:", "needs a variable name")]
    [InlineData("$var:Nobody + 1", "no variable named \"Nobody\"")]
    [InlineData("$x", "$ starts a reference")]
    public void Check_Problem_SaysWhatToDo(string expression, string expected)
    {
        var problems = Check(expression, Names, Steps);

        Assert.Contains(problems, problem => problem.Message.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Check_TooLong_SaysTheLimit()
    {
        Assert.Equal([$"\"Condition\": Keep the expression to {ExpressionCheck.MaxLength} characters."], Check(new string('1', ExpressionCheck.MaxLength + 1), Names, Steps).Select(issue => issue.Message));
    }

    [Fact]
    public void Check_ManyProblems_ReportsAtMostThree()
    {
        Assert.Equal(3, Check("a + b + c + d + e", Names, Steps).Count);
    }

    [Fact]
    public void Check_NamesNotLoaded_AcceptsAnyVariable()
    {
        Assert.Empty(Check("$var:Anything", WorkspaceNames.Empty, []));
    }

    [Fact]
    public void Check_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => Check("1", null!, Steps));
        Assert.Throws<ArgumentNullException>(() => Check("1", Names, null!));
        Assert.Empty(Check(null, Names, Steps));
    }

    [Fact]
    public void Check_VariableAWidgetSets_IsKnown()
    {
        Assert.Empty(ExpressionCheck.Check(Field, "$var:Total > 1", Names, new HashSet<string> { "Total" }, Steps));
    }

    private static IReadOnlyList<ValidationIssue> Check(string? expression, WorkspaceNames names, IEnumerable<string> steps) =>
        ExpressionCheck.Check(Field, expression, names, new HashSet<string>(), steps);
}
