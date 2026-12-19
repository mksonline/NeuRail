using System.Globalization;
using NeuRail.Core.References;

namespace NeuRail.Core.Expressions;

/// <summary>
/// Reads an expression into nodes by recursive descent. A syntax problem is an <see cref="ExpressionException"/> that
/// carries its position. A name problem (an unknown function or name, a reference expressions can't read) is one too,
/// unless the parser collects problems for <see cref="Expression.Analyze"/>: then it is recorded and reading goes on.
/// </summary>
internal sealed class ExpressionParser(string text, ExpressionOptions options, List<ExpressionProblem>? problems = null)
{
    private static readonly string[] Operators = ["==", "!=", "<=", ">=", "&&", "||", "+", "-", "*", "/", "%", "^", "<", ">", "=", "?", ":", "!"];

    private int _at;
    private int _depth;

    /// <summary>The variable names read, each once, in order.</summary>
    public List<string> Variables { get; } = [];

    /// <summary>The step labels read, each once, in order.</summary>
    public List<string> Steps { get; } = [];

    /// <summary>The columns read, as written, each once, in order.</summary>
    public List<string> Columns { get; } = [];

    /// <summary>The functions called, in lower case, each once, in order.</summary>
    public List<string> Functions { get; } = [];

    public ExpressionNode ParseAll()
    {
        var node = Conditional();
        SkipSpace();
        if (_at < text.Length)
        {
            var c = text[_at];
            throw Fail(c switch
            {
                ')' => "A ) has no matching (. Remove it, or add the ( it closes.",
                ',' => "A comma only separates the values of a function, as in max(1, 2).",
                _ when !CanStartValue(c) && !Operators.Any(op => op[0] == c) => $"{c} isn't allowed in an expression.",
                _ => $"An operator is missing before {Describe()}.",
            });
        }

        return node;
    }

    private ExpressionNode Conditional()
    {
        Enter();
        var condition = Or();
        if (Accept("?"))
        {
            var whenTrue = Conditional();
            if (!Accept(":"))
            {
                throw Fail("A ? needs a : after its first value, as in a > 1 ? \"big\" : \"small\".");
            }

            var whenFalse = Conditional();
            condition = new ConditionalNode(condition, whenTrue, whenFalse);
        }

        _depth--;
        return condition;
    }

    private ExpressionNode Or() => Chain(And, "||");

    private ExpressionNode And() => Chain(Equality, "&&");

    private ExpressionNode Equality() => Chain(Comparison, "==", "!=", "=");

    private ExpressionNode Comparison() => Chain(Additive, "<=", ">=", "<", ">");

    private ExpressionNode Additive() => Chain(Multiplicative, "+", "-");

    private ExpressionNode Multiplicative() => Chain(Unary, "*", "/", "%");

    private ExpressionNode Chain(Func<ExpressionNode> next, params string[] operators)
    {
        var left = next();
        while (operators.FirstOrDefault(Peek) is { } op)
        {
            _at += op.Length;
            left = new BinaryNode(op == "=" ? "==" : op, left, next());
        }

        return left;
    }

    private ExpressionNode Unary()
    {
        if (Peek("!") && !Peek("!="))
        {
            return UnaryOf("!");
        }

        return Peek("-") ? UnaryOf("-") : Peek("+") ? UnaryOf("+") : Power();

        ExpressionNode UnaryOf(string op)
        {
            _at += op.Length;
            Enter();
            var operand = Unary();
            _depth--;
            return new UnaryNode(op, operand);
        }
    }

    private ExpressionNode Power()
    {
        var left = Primary();
        if (!Accept("^"))
        {
            return left;
        }

        Enter();
        var right = Unary(); // right-associative: 2 ^ 3 ^ 2 is 2 ^ 9
        _depth--;
        return new BinaryNode("^", left, right);
    }

    private ExpressionNode Primary()
    {
        SkipSpace();
        if (_at >= text.Length)
        {
            throw Fail("The expression ends with an operator. Add the value that follows it.");
        }

        var c = text[_at];
        if (char.IsAsciiDigit(c) || (c == '.' && _at + 1 < text.Length && char.IsAsciiDigit(text[_at + 1])))
        {
            return Number();
        }

        if (c is '\'' or '"')
        {
            var end = text.IndexOf(c, _at + 1);
            if (end < 0)
            {
                throw Fail($"A text that starts with {c} isn't closed. Add the closing {c}.");
            }

            var value = text[(_at + 1)..end];
            _at = end + 1;
            return new LiteralNode(value);
        }

        if (c == '$')
        {
            return Reference();
        }

        if (char.IsAsciiLetter(c) || c == '_')
        {
            return Word();
        }

        if (c == '(')
        {
            _at++;
            var inner = Conditional();
            if (!Accept(")"))
            {
                throw Fail("A ( isn't closed. Add the ) that closes it.");
            }

            return inner;
        }

        throw Fail(c switch
        {
            ')' => "A value is missing before ).",
            ',' => "A value is missing before the comma.",
            _ when Operators.Any(op => op[0] == c) => $"{c} needs a value before it.",
            _ => $"{c} isn't allowed in an expression.",
        });
    }

    private LiteralNode Number()
    {
        var start = _at;
        while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
        {
            _at++;
        }

        var token = text[start.._at];
        return decimal.TryParse(token, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? new LiteralNode(number)
            : throw Fail($"{token} isn't a number.", start);
    }

    private ExpressionNode Reference()
    {
        var start = _at;
        var syntax = ReferenceSyntax.All.FirstOrDefault(each => text.AsSpan(_at).StartsWith(each.Prefix, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail("$ starts a reference: write $var:Name.");
        var end = _at + syntax.Prefix.Length;
        while (end < text.Length && ReferenceNames.IsPart(text[end]))
        {
            end++;
        }

        var name = text[(_at + syntax.Prefix.Length)..end];
        _at = end;
        if (syntax != ReferenceSyntax.Variable)
        {
            return Problem($"Expressions can't read {syntax.Resource}s ({syntax.Prefix}). Use a variable ($var:) instead.", start);
        }

        if (!ReferenceNames.IsValid(name))
        {
            return Problem("$var: needs a variable name right after it.", start);
        }

        Note(Variables, name, ReferenceNames.Comparer);
        return new VariableNode(name);
    }

    private ExpressionNode Word()
    {
        var start = _at;
        while (_at < text.Length && (char.IsAsciiLetterOrDigit(text[_at]) || text[_at] is '_' or '.'))
        {
            _at++;
        }

        var word = text[start.._at].TrimEnd('.');
        _at = start + word.Length;
        SkipSpace();
        if (_at < text.Length && text[_at] == '(')
        {
            _at++;
            return Call(word, start);
        }

        var parts = word.Split('.');
        var head = parts[0].ToLowerInvariant();
        if (head == "steps")
        {
            if (parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0)
            {
                Note(Steps, parts[1], StringComparer.OrdinalIgnoreCase);
                return new StepNode(parts[1], parts[2]);
            }

            return Problem($"{word}: write steps.<widget label>.<field>, for example steps.Summary.text.", start);
        }

        if (parts.Length == 1 && head is "true" or "false" or "null")
        {
            return new LiteralNode(head switch { "true" => true, "false" => false, _ => null });
        }

        if (head is "item" or "index" or "round")
        {
            return new LoopNode(word);
        }

        if (options.AllowColumns && parts.Length <= 2 && parts.All(part => part.Length > 0))
        {
            Note(Columns, word, StringComparer.OrdinalIgnoreCase);
            return parts.Length == 2 ? new ColumnNode(parts[0], parts[1]) : new ColumnNode(null, parts[0]);
        }

        return Problem(options.AllowColumns
            ? $"{word} isn't a column or a name expressions know. Write a column as name or Table.name, a variable as $var:{parts[0]}."
            : $"{word} isn't a name expressions know. Write a variable as $var:{parts[0]}, a step's result as steps.<label>.<field>.", start);
    }

    private ExpressionNode Call(string name, int start)
    {
        var known = ExpressionLanguage.Functions.Contains(name);
        if (!known)
        {
            Problem(
                $"{name} isn't a function expressions can use. Try one of: {string.Join(", ", ExpressionLanguage.Functions.Order(StringComparer.Ordinal))}.",
                start);
        }
        else
        {
            Note(Functions, name.ToLowerInvariant(), StringComparer.Ordinal);
        }

        Enter();
        var arguments = new List<ExpressionNode>();
        if (!Accept(")"))
        {
            do
            {
                arguments.Add(Conditional());
            }
            while (Accept(","));

            if (!Accept(")"))
            {
                throw Fail($"The call to {name} isn't closed. Add the ) that closes it.");
            }
        }

        _depth--;
        return known ? new CallNode(name.ToLowerInvariant(), arguments) : new LiteralNode(null);
    }

    private void Enter()
    {
        if (++_depth > ExpressionLanguage.MaxDepth)
        {
            throw Fail($"The expression is nested too deeply; keep it under {ExpressionLanguage.MaxDepth} levels.");
        }
    }

    private static bool CanStartValue(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '\'' or '"' or '$' or '(';

    private static void Note(List<string> names, string name, StringComparer comparer)
    {
        if (!names.Contains(name, comparer))
        {
            names.Add(name);
        }
    }

    /// <summary>A name problem: thrown when parsing, recorded (with a placeholder node) when analysing.</summary>
    private LiteralNode Problem(string message, int at)
    {
        if (problems is null)
        {
            throw Fail(message, at);
        }

        problems.Add(new ExpressionProblem(message, at));
        return new LiteralNode(null);
    }

    private ExpressionException Fail(string message, int? at = null) => new(message) { Position = Math.Min(at ?? _at, text.Length) };

    private bool Peek(string op)
    {
        SkipSpace();
        return string.CompareOrdinal(text, _at, op, 0, op.Length) == 0;
    }

    private bool Accept(string op)
    {
        if (!Peek(op))
        {
            return false;
        }

        _at += op.Length;
        return true;
    }

    private void SkipSpace()
    {
        while (_at < text.Length && char.IsWhiteSpace(text[_at]))
        {
            _at++;
        }
    }

    private string Describe()
    {
        var end = _at;
        while (end < text.Length && end - _at < 20 && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }

        return text[_at..end];
    }
}
