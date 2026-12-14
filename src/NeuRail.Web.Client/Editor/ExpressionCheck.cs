using NeuRail.Core.Expressions;
using NeuRail.Core.References;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Checks an Expression field while it is typed (R1.49, DEC-046): its syntax and the names it uses. It reads
/// <c>$var:</c> names, <c>steps.&lt;label&gt;.&lt;field&gt;</c>, <c>item</c>, <c>index</c>, <c>round</c> and the
/// allowed functions, and never <c>$api:</c> or <c>$store:</c>. It doesn't evaluate anything; when it finds nothing,
/// Core's parser (<see cref="Expression.Parse"/>), the one the engine evaluates with, reads the expression too.
/// </summary>
public static class ExpressionCheck
{
    /// <summary>The longest expression, in characters (<see cref="ExpressionLanguage.MaxLength"/>).</summary>
    public const int MaxLength = ExpressionLanguage.MaxLength;

    /// <summary>The functions expressions can call (<see cref="ExpressionLanguage.Functions"/>).</summary>
    public static IReadOnlySet<string> Functions => ExpressionLanguage.Functions;

    private static IReadOnlySet<string> Words => ExpressionLanguage.Words;

    private static readonly string[] Operators = ["==", "!=", "<=", ">=", "&&", "||", "+", "-", "*", "/", "%", "^", "<", ">", "=", "?", ":"];

    /// <summary>Checks an expression.</summary>
    /// <param name="expression">The expression; empty is fine.</param>
    /// <param name="names">The workspace's names, to flag unknown variables.</param>
    /// <param name="steps">The labels (or ids) of the widgets on the canvas, for <c>steps.&lt;label&gt;</c>.</param>
    /// <returns>Up to three problems, each with what to do; empty when it looks right.</returns>
    public static IReadOnlyList<string> Check(string? expression, WorkspaceNames names, IEnumerable<string> steps)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(steps);
        var text = expression ?? string.Empty;
        if (text.Length > MaxLength)
        {
            return [$"Keep the expression to {MaxLength} characters."];
        }

        var labels = new HashSet<string>(steps, StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var open = new Stack<bool>(); // true for a function's parentheses
        var expectValue = true;
        var any = false;
        var i = 0;
        while (i < text.Length && problems.Count < 3)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            any = true;
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                var start = i;
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.'))
                {
                    i++;
                }

                Value(text[start..i]);
            }
            else if (c is '\'' or '"')
            {
                var end = text.IndexOf(c, i + 1);
                if (end < 0)
                {
                    problems.Add($"A text that starts with {c} isn't closed. Add the closing {c}.");
                    break;
                }

                Value(text[i..(end + 1)]);
                i = end + 1;
            }
            else if (c == '$')
            {
                i = Reference(i);
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '_' or '.'))
                {
                    i++;
                }

                var word = text[start..i].TrimEnd('.');
                var next = i;
                while (next < text.Length && char.IsWhiteSpace(text[next]))
                {
                    next++;
                }

                if (next < text.Length && text[next] == '(')
                {
                    Call(word);
                    i = next + 1;
                }
                else
                {
                    Name(word);
                }
            }
            else if (c == '(')
            {
                if (!expectValue)
                {
                    problems.Add("An operator is missing before (.");
                }

                open.Push(false);
                expectValue = true;
                i++;
            }
            else if (c == ')')
            {
                if (open.Count == 0)
                {
                    problems.Add("A ) has no matching (. Remove it, or add the ( it closes.");
                }
                else if (expectValue && !(open.Peek() && text[..i].TrimEnd().EndsWith('(')))
                {
                    problems.Add("A value is missing before ).");
                }

                if (open.Count > 0)
                {
                    open.Pop();
                }

                expectValue = false;
                i++;
            }
            else if (c == ',')
            {
                if (open.Count == 0 || !open.Peek())
                {
                    problems.Add("A comma only separates the values of a function, as in max(1, 2).");
                }
                else if (expectValue)
                {
                    problems.Add("A value is missing before the comma.");
                }

                expectValue = true;
                i++;
            }
            else if (c == '!' && (i + 1 >= text.Length || text[i + 1] != '='))
            {
                Unary("!");
                i++;
            }
            else if (Operators.FirstOrDefault(op => string.CompareOrdinal(text, i, op, 0, op.Length) == 0) is { } op)
            {
                if (expectValue && op is "-" or "+")
                {
                    Unary(op);
                }
                else
                {
                    Binary(op);
                }

                i += op.Length;
            }
            else
            {
                problems.Add($"{c} isn't allowed in an expression.");
                i++;
            }
        }

        if (problems.Count == 0 && open.Count > 0)
        {
            problems.Add("A ( isn't closed. Add the ) that closes it.");
        }

        if (problems.Count == 0 && any && expectValue)
        {
            problems.Add("The expression ends with an operator. Add the value that follows it.");
        }

        if (problems.Count == 0 && any)
        {
            try
            {
                Expression.Parse(text);
            }
            catch (ExpressionException exception)
            {
                problems.Add(exception.Message);
            }
        }

        return problems;

        void Value(string token)
        {
            if (!expectValue)
            {
                problems.Add($"An operator is missing before {token}.");
            }

            expectValue = false;
        }

        void Unary(string op)
        {
            if (!expectValue)
            {
                Binary(op);
            }
        }

        void Binary(string op)
        {
            if (expectValue)
            {
                problems.Add($"{op} needs a value before it.");
            }

            expectValue = true;
        }

        void Call(string word)
        {
            if (!Functions.Contains(word))
            {
                problems.Add($"{word} isn't a function expressions can use. Try one of: {string.Join(", ", Functions.Order(StringComparer.Ordinal))}.");
            }

            if (!expectValue)
            {
                problems.Add($"An operator is missing before {word}.");
            }

            open.Push(true);
            expectValue = true;
        }

        void Name(string word)
        {
            Value(word);
            var parts = word.Split('.');
            if (parts[0].Equals("steps", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length < 3)
                {
                    problems.Add($"{word}: write steps.<widget label>.<field>, for example steps.Summary.text.");
                }
                else if (!labels.Contains(parts[1]))
                {
                    problems.Add($"steps.{parts[1]}: no widget on the canvas has the label or id {parts[1]}.");
                }
            }
            else if (!Words.Contains(parts[0]))
            {
                problems.Add($"{word} isn't a name expressions know. Write a variable as $var:{parts[0]}, a step's result as steps.<label>.<field>.");
            }
        }

        int Reference(int at)
        {
            if (ReferenceSyntax.All.FirstOrDefault(each => text.AsSpan(at).StartsWith(each.Prefix, StringComparison.OrdinalIgnoreCase)) is { } syntax)
            {
                var end = at + syntax.Prefix.Length;
                while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
                {
                    end++;
                }

                var name = text[(at + syntax.Prefix.Length)..end];
                Value(text[at..end]);
                if (syntax != ReferenceSyntax.Variable)
                {
                    problems.Add($"Expressions can't read {syntax.Resource}s ({syntax.Prefix}). Use a variable ($var:) instead.");
                }
                else if (!ReferenceNames.IsValid(name))
                {
                    problems.Add("$var: needs a variable name right after it.");
                }
                else if (names.Loaded && !names.Variables.Contains(name))
                {
                    problems.Add($"The variable {name} doesn't exist. Add it on the Variables page, or pick another.");
                }

                return end;
            }

            problems.Add("$ starts a reference: write $var:Name.");
            return at + 1;
        }
    }
}
