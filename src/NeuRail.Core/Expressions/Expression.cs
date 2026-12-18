using System.Globalization;
using NeuRail.Core.References;

namespace NeuRail.Core.Expressions;

/// <summary>
/// A parsed expression of an Expression field (R1.49, DEC-046): numbers, text in quotes, <c>true</c>, <c>false</c> and
/// <c>null</c>; <c>$var:Name</c>, <c>steps.&lt;label&gt;.&lt;field&gt;</c> and the loop values <c>item</c>, <c>index</c> and
/// <c>round</c>; the operators <c>+ - * / % ^</c>, <c>== != = &lt; &lt;= &gt; &gt;=</c>, <c>&amp;&amp; || !</c> and
/// <c>? :</c>; and calls to the functions in <see cref="ExpressionLanguage.Functions"/>. The evaluator is sandboxed by
/// construction: it can only call those functions and read what an <see cref="IExpressionScope"/> offers, never
/// <c>$api:</c> values, store paths, files, the network or reflection, and it keeps to <see cref="ExpressionLimits"/>.
/// </summary>
public sealed class Expression
{
    private readonly ExpressionNode _root;
    private readonly bool _emptyInEmptyOut;

    private Expression(string text, ExpressionNode root, bool emptyInEmptyOut)
    {
        Text = text;
        _root = root;
        _emptyInEmptyOut = emptyInEmptyOut;
    }

    /// <summary>The expression as written.</summary>
    public string Text { get; }

    /// <summary>Reads an expression.</summary>
    /// <param name="text">The expression, at most <see cref="ExpressionLanguage.MaxLength"/> characters.</param>
    /// <returns>The parsed expression.</returns>
    /// <exception cref="ExpressionException">The expression is empty, too long or not well formed; the message says why.</exception>
    public static Expression Parse(string text) => Parse(text, ExpressionOptions.Default);

    /// <summary>Reads an expression with options, such as column references for Calculate's formulas.</summary>
    /// <param name="text">The expression, at most <see cref="ExpressionLanguage.MaxLength"/> characters.</param>
    /// <param name="options">What the expression may use beyond the defaults.</param>
    /// <returns>The parsed expression.</returns>
    /// <exception cref="ExpressionException">The expression is empty, too long or not well formed; the message says why.</exception>
    public static Expression Parse(string text, ExpressionOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        if (CheckText(text) is { } problem)
        {
            throw new ExpressionException(problem.Message) { Position = problem.Position };
        }

        return new Expression(text, new ExpressionParser(text, options).ParseAll(), options.AllowColumns);
    }

    /// <summary>
    /// Reads an expression without throwing (Q8): the problems found, each with its position, and the names it uses.
    /// The editor checks Expression fields with it, so the editor and the engine read expressions with one parser. A
    /// syntax problem ends the reading; name problems (an unknown function or name, a reference expressions can't read)
    /// are all collected first.
    /// </summary>
    /// <param name="text">The expression.</param>
    /// <param name="options">What the expression may use beyond the defaults; <see cref="ExpressionOptions.Default"/> when <see langword="null"/>.</param>
    /// <returns>The analysis; <see cref="ExpressionAnalysis.IsValid"/> when <see cref="Parse(string, ExpressionOptions)"/> would succeed.</returns>
    public static ExpressionAnalysis Analyze(string text, ExpressionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (CheckText(text) is { } problem)
        {
            return new ExpressionAnalysis([problem], [], [], [], []);
        }

        var problems = new List<ExpressionProblem>();
        var parser = new ExpressionParser(text, options ?? ExpressionOptions.Default, problems);
        try
        {
            parser.ParseAll();
        }
        catch (ExpressionException exception)
        {
            problems.Add(new ExpressionProblem(exception.Message, exception.Position));
        }

        return new ExpressionAnalysis(problems, parser.Variables, parser.Steps, parser.Columns, parser.Functions);
    }

    private static ExpressionProblem? CheckText(string text) =>
        text.Length > ExpressionLanguage.MaxLength ? new ExpressionProblem($"Keep the expression to {ExpressionLanguage.MaxLength} characters.", ExpressionLanguage.MaxLength)
        : string.IsNullOrWhiteSpace(text) ? new ExpressionProblem("The expression is empty.", 0)
        : null;

    /// <summary>The variable names the expression reads, each once, in the order they first appear.</summary>
    /// <returns>The names, as written after <c>$var:</c>.</returns>
    public IReadOnlyList<string> Variables()
    {
        var names = new List<string>();
        Collect(_root);
        return names;

        void Collect(ExpressionNode node)
        {
            switch (node)
            {
                case VariableNode variable when !names.Contains(variable.Name, ReferenceNames.Comparer):
                    names.Add(variable.Name);
                    break;
                case UnaryNode unary:
                    Collect(unary.Operand);
                    break;
                case BinaryNode binary:
                    Collect(binary.Left);
                    Collect(binary.Right);
                    break;
                case ConditionalNode conditional:
                    Collect(conditional.Condition);
                    Collect(conditional.WhenTrue);
                    Collect(conditional.WhenFalse);
                    break;
                case CallNode call:
                    call.Arguments.ToList().ForEach(Collect);
                    break;
            }
        }
    }

    /// <summary>Evaluates the expression.</summary>
    /// <param name="scope">The variables, step results and loop values it may read.</param>
    /// <param name="limits">The limits; <see cref="ExpressionLimits.Default"/> when <see langword="null"/>.</param>
    /// <returns>
    /// The value: <see langword="null"/>, a <see cref="string"/>, a <see cref="bool"/>, a <see cref="decimal"/>, a
    /// <see cref="DateTimeOffset"/> or a list of those. <see cref="ExpressionValues.ToText"/> writes it as text.
    /// </returns>
    /// <exception cref="ExpressionException">The evaluation failed or went past a limit; the message says why.</exception>
    public object? Evaluate(IExpressionScope scope, ExpressionLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return new ExpressionEvaluator(scope, limits ?? ExpressionLimits.Default, _emptyInEmptyOut).Evaluate(_root);
    }

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>Writes expression values as text, the way properties and variables receive them.</summary>
public static class ExpressionValues
{
    /// <summary>Writes a value as text: numbers without trailing zeros and in the invariant culture, <c>true</c> or <c>false</c>, dates in ISO 8601, nothing for <see langword="null"/>, and list items joined by ", ".</summary>
    /// <param name="value">A value <see cref="Expression.Evaluate"/> returned.</param>
    /// <returns>The text.</returns>
    public static string ToText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        bool flag => flag ? "true" : "false",
        decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        IReadOnlyList<object?> list => string.Join(", ", list.Select(ToText)),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>What an expression may use beyond the defaults.</summary>
public sealed record ExpressionOptions
{
    /// <summary>The defaults: variables, step results, loop values and functions.</summary>
    public static ExpressionOptions Default { get; } = new();

    /// <summary>
    /// Column references for formulas over a table, such as Calculate's: <c>amount</c> or <c>Invoices.amount</c>, read
    /// through <see cref="IExpressionScope.TryGetColumn"/>. Arithmetic on an empty cell gives an empty result (empty in,
    /// empty out: never 0, never a failure), so a row with a missing value keeps an empty result.
    /// </summary>
    public static ExpressionOptions Columns { get; } = new() { AllowColumns = true };

    /// <summary>Whether a plain name, or <c>Table.name</c>, is a column reference.</summary>
    public bool AllowColumns { get; init; }
}

/// <summary>A problem <see cref="Expression.Analyze"/> found.</summary>
/// <param name="Message">What is wrong and what to do, in plain words.</param>
/// <param name="Position">Where it is, as a zero-based index into the expression.</param>
public sealed record ExpressionProblem(string Message, int Position);

/// <summary>What <see cref="Expression.Analyze"/> found in an expression.</summary>
/// <param name="Problems">The problems, in order; empty when the expression is well formed.</param>
/// <param name="Variables">The variable names read, as written after <c>$var:</c>, each once.</param>
/// <param name="Steps">The step labels read through <c>steps.&lt;label&gt;.&lt;field&gt;</c>, each once.</param>
/// <param name="Columns">The columns read, as written (<c>amount</c> or <c>Invoices.amount</c>), each once.</param>
/// <param name="Functions">The allowed functions called, in lower case, each once.</param>
public sealed record ExpressionAnalysis(
    IReadOnlyList<ExpressionProblem> Problems,
    IReadOnlyList<string> Variables,
    IReadOnlyList<string> Steps,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string> Functions)
{
    /// <summary>Whether the expression has no problems.</summary>
    public bool IsValid => Problems.Count == 0;
}

internal abstract record ExpressionNode;

internal sealed record LiteralNode(object? Value) : ExpressionNode;

internal sealed record VariableNode(string Name) : ExpressionNode;

internal sealed record StepNode(string Step, string Field) : ExpressionNode;

internal sealed record LoopNode(string Name) : ExpressionNode;

internal sealed record ColumnNode(string? Table, string Column) : ExpressionNode;

internal sealed record UnaryNode(string Operator, ExpressionNode Operand) : ExpressionNode;

internal sealed record BinaryNode(string Operator, ExpressionNode Left, ExpressionNode Right) : ExpressionNode;

internal sealed record ConditionalNode(ExpressionNode Condition, ExpressionNode WhenTrue, ExpressionNode WhenFalse) : ExpressionNode;

internal sealed record CallNode(string Name, IReadOnlyList<ExpressionNode> Arguments) : ExpressionNode;
