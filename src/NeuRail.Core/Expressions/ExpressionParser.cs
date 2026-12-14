using System.Globalization;
using NeuRail.Core.References;

namespace NeuRail.Core.Expressions;

/// <summary>Reads an expression into nodes by recursive descent; every problem is an <see cref="ExpressionException"/>.</summary>
internal sealed class ExpressionParser(string text)
{
    private static readonly string[] Operators = ["==", "!=", "<=", ">=", "&&", "||", "+", "-", "*", "/", "%", "^", "<", ">", "=", "?", ":", "!"];

    private int _at;
    private int _depth;

    public ExpressionNode ParseAll()
    {
        var node = Conditional();
        SkipSpace();
        if (_at < text.Length)
        {
            throw new ExpressionException(text[_at] == ')'
                ? "A ) has no matching (. Remove it, or add the ( it closes."
                : $"An operator is missing before {Describe()}.");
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
                throw new ExpressionException("A ? needs a : after its first value, as in a > 1 ? \"big\" : \"small\".");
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
            throw new ExpressionException("The expression ends with an operator. Add the value that follows it.");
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
                throw new ExpressionException($"A text that starts with {c} isn't closed. Add the closing {c}.");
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
                throw new ExpressionException("A ( isn't closed. Add the ) that closes it.");
            }

            return inner;
        }

        throw new ExpressionException(c switch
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
            : throw new ExpressionException($"{token} isn't a number.");
    }

    private VariableNode Reference()
    {
        var syntax = ReferenceSyntax.All.FirstOrDefault(each => text.AsSpan(_at).StartsWith(each.Prefix, StringComparison.OrdinalIgnoreCase))
            ?? throw new ExpressionException("$ starts a reference: write $var:Name.");
        var end = _at + syntax.Prefix.Length;
        while (end < text.Length && ReferenceNames.IsPart(text[end]))
        {
            end++;
        }

        var name = text[(_at + syntax.Prefix.Length)..end];
        if (syntax != ReferenceSyntax.Variable)
        {
            throw new ExpressionException($"Expressions can't read {syntax.Resource}s ({syntax.Prefix}). Use a variable ($var:) instead.");
        }

        if (!ReferenceNames.IsValid(name))
        {
            throw new ExpressionException("$var: needs a variable name right after it.");
        }

        _at = end;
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
            return Call(word);
        }

        var parts = word.Split('.');
        var head = parts[0].ToLowerInvariant();
        if (head == "steps")
        {
            return parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0
                ? new StepNode(parts[1], parts[2])
                : throw new ExpressionException($"{word}: write steps.<widget label>.<field>, for example steps.Summary.text.");
        }

        if (parts.Length == 1 && head is "true" or "false" or "null")
        {
            return new LiteralNode(head switch { "true" => true, "false" => false, _ => null });
        }

        return head is "item" or "index" or "round"
            ? new LoopNode(word)
            : throw new ExpressionException($"{word} isn't a name expressions know. Write a variable as $var:{parts[0]}, a step's result as steps.<label>.<field>.");
    }

    private CallNode Call(string name)
    {
        if (!ExpressionLanguage.Functions.Contains(name))
        {
            throw new ExpressionException(
                $"{name} isn't a function expressions can use. Try one of: {string.Join(", ", ExpressionLanguage.Functions.Order(StringComparer.Ordinal))}.");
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
                throw new ExpressionException($"The call to {name} isn't closed. Add the ) that closes it.");
            }
        }

        _depth--;
        return new CallNode(name.ToLowerInvariant(), arguments);
    }

    private void Enter()
    {
        if (++_depth > ExpressionLanguage.MaxDepth)
        {
            throw new ExpressionException($"The expression is nested too deeply; keep it under {ExpressionLanguage.MaxDepth} levels.");
        }
    }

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
