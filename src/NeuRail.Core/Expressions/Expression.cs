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

    private Expression(string text, ExpressionNode root)
    {
        Text = text;
        _root = root;
    }

    /// <summary>The expression as written.</summary>
    public string Text { get; }

    /// <summary>Reads an expression.</summary>
    /// <param name="text">The expression, at most <see cref="ExpressionLanguage.MaxLength"/> characters.</param>
    /// <returns>The parsed expression.</returns>
    /// <exception cref="ExpressionException">The expression is empty, too long or not well formed; the message says why.</exception>
    public static Expression Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > ExpressionLanguage.MaxLength)
        {
            throw new ExpressionException($"Keep the expression to {ExpressionLanguage.MaxLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ExpressionException("The expression is empty.");
        }

        return new Expression(text, new ExpressionParser(text).ParseAll());
    }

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
        return new ExpressionEvaluator(scope, limits ?? ExpressionLimits.Default).Evaluate(_root);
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

internal abstract record ExpressionNode;

internal sealed record LiteralNode(object? Value) : ExpressionNode;

internal sealed record VariableNode(string Name) : ExpressionNode;

internal sealed record StepNode(string Step, string Field) : ExpressionNode;

internal sealed record LoopNode(string Name) : ExpressionNode;

internal sealed record UnaryNode(string Operator, ExpressionNode Operand) : ExpressionNode;

internal sealed record BinaryNode(string Operator, ExpressionNode Left, ExpressionNode Right) : ExpressionNode;

internal sealed record ConditionalNode(ExpressionNode Condition, ExpressionNode WhenTrue, ExpressionNode WhenFalse) : ExpressionNode;

internal sealed record CallNode(string Name, IReadOnlyList<ExpressionNode> Arguments) : ExpressionNode;
