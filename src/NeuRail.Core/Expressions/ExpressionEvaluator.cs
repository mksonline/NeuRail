using System.Collections;
using System.Diagnostics;
using System.Globalization;

namespace NeuRail.Core.Expressions;

/// <summary>
/// Evaluates parsed nodes within <see cref="ExpressionLimits"/>; every failure is an <see cref="ExpressionException"/>.
/// With <paramref name="emptyInEmptyOut"/> (formulas over a table), arithmetic on an empty value gives an empty result.
/// </summary>
internal sealed class ExpressionEvaluator(IExpressionScope scope, ExpressionLimits limits, bool emptyInEmptyOut = false)
{
    private const int MaxFormatLength = 50;

    private static readonly HashSet<string> Aggregates = new(StringComparer.Ordinal) { "sum", "avg", "min", "max", "count" };

    private readonly long _started = Stopwatch.GetTimestamp();
    private int _operations;

    public object? Evaluate(ExpressionNode node)
    {
        Spend(1);
        return node switch
        {
            LiteralNode literal => literal.Value,
            VariableNode variable => scope.TryGetVariable(variable.Name, out var value)
                ? Normalize(value)
                : throw new ExpressionException($"The variable {variable.Name} doesn't exist. Add it on the Variables page, or set it earlier in the run."),
            StepNode step => scope.TryGetStep(step.Step, step.Field, out var value)
                ? Normalize(value)
                : throw new ExpressionException($"steps.{step.Step}.{step.Field} has no value: no step with that label or id has run with that output."),
            LoopNode loop => scope.TryGetLoopValue(loop.Name.ToLowerInvariant(), out var value)
                ? Normalize(value)
                : throw new ExpressionException($"{loop.Name} only has a value inside a loop."),
            ColumnNode column => Single(column, Column(column)),
            UnaryNode unary => Unary(unary.Operator, Evaluate(unary.Operand)),
            BinaryNode binary => Binary(binary),
            ConditionalNode conditional => Evaluate(Truth(Evaluate(conditional.Condition), "?") ? conditional.WhenTrue : conditional.WhenFalse),
            CallNode call => Call(call),
            _ => throw new UnreachableException(),
        };
    }

    private object? Unary(string op, object? operand) => op switch
    {
        "-" or "+" when emptyInEmptyOut && IsEmpty(operand) => null,
        "!" => !Truth(operand, "!"),
        "-" => Checked(() => -Number(operand, "-")),
        _ => Number(operand, "+"),
    };

    private object? Binary(BinaryNode node)
    {
        switch (node.Operator)
        {
            case "&&":
                return Truth(Evaluate(node.Left), "&&") && Truth(Evaluate(node.Right), "&&");
            case "||":
                return Truth(Evaluate(node.Left), "||") || Truth(Evaluate(node.Right), "||");
        }

        var left = Evaluate(node.Left);
        var right = Evaluate(node.Right);
        if (emptyInEmptyOut && node.Operator is "+" or "-" or "*" or "/" or "%" or "^" && (IsEmpty(left) || IsEmpty(right))
            && !(node.Operator == "+" && (IsText(left) || IsText(right))))
        {
            // Empty in, empty out: a missing cell never counts as 0 and never fails the formula; + still joins text.
            return null;
        }

        return node.Operator switch
        {
            "+" => Add(left, right),
            "-" => Checked(() => Number(left, "-") - Number(right, "-")),
            "*" => Checked(() => Number(left, "*") * Number(right, "*")),
            "/" => Divide(Number(left, "/"), Number(right, "/"), static (a, b) => a / b),
            "%" => Divide(Number(left, "%"), Number(right, "%"), static (a, b) => a % b),
            "^" => Power(Number(left, "^"), Number(right, "^")),
            "==" => AreEqual(left, right),
            "!=" => !AreEqual(left, right),
            _ => Compare(left, right, node.Operator) switch
            {
                var order when node.Operator == "<" => order < 0,
                var order when node.Operator == "<=" => order <= 0,
                var order when node.Operator == ">" => order > 0,
                var order => order >= 0,
            },
        };
    }

    private object Add(object? left, object? right)
    {
        if (TryNumber(left, out var a) && TryNumber(right, out var b))
        {
            return Checked(() => a + b);
        }

        if (left is string || right is string)
        {
            return Text(ExpressionValues.ToText(left) + ExpressionValues.ToText(right));
        }

        throw new ExpressionException("+ adds numbers or joins text.");
    }

    private static bool IsEmpty(object? value) => value is null or "";

    private static bool IsText(object? value) => value is string { Length: > 0 } && !TryNumber(value, out _);

    private static decimal Divide(decimal left, decimal right, Func<decimal, decimal, decimal> operation) =>
        right == 0 ? throw new ExpressionException("An expression divides by zero.") : Checked(() => operation(left, right));

    private static decimal Power(decimal number, decimal exponent)
    {
        var result = Math.Pow((double)number, (double)exponent);
        return double.IsFinite(result) && Math.Abs(result) < (double)decimal.MaxValue
            ? (decimal)result
            : throw new ExpressionException("^ gave a number too large or not a number.");
    }

    private object? Call(CallNode call)
    {
        var name = call.Name;
        if (name == "if")
        {
            Arity(call, 3, 3);
            return Evaluate(Truth(Evaluate(call.Arguments[0]), "if") ? call.Arguments[1] : call.Arguments[2]);
        }

        if (name == "coalesce")
        {
            Arity(call, 1, int.MaxValue);
            foreach (var argument in call.Arguments)
            {
                if (Evaluate(argument) is { } value && value is not "")
                {
                    return value;
                }
            }

            return null;
        }

        if (Aggregates.Contains(name) && call.Arguments.Any(argument => argument is ColumnNode))
        {
            return Aggregate(call);
        }

        var args = call.Arguments.Select(Evaluate).ToList();
        switch (name)
        {
            case "now":
                Arity(call, 0, 0);
                return scope.Now;
            case "today":
                Arity(call, 0, 0);
                return new DateTimeOffset(scope.Now.UtcDateTime.Date, TimeSpan.Zero);
            case "year":
                Arity(call, 1, 1);
                return args[0] is null ? null : (decimal)Date(args[0], name).Year;
            case "month":
                Arity(call, 1, 1);
                return args[0] is null ? null : (decimal)Date(args[0], name).Month;
            case "day":
                Arity(call, 1, 1);
                return args[0] is null ? null : (decimal)Date(args[0], name).Day;
            case "days":
                Arity(call, 2, 2);
                return args[0] is null || args[1] is null
                    ? null
                    : (decimal)(Date(args[1], name).UtcDateTime.Date - Date(args[0], name).UtcDateTime.Date).TotalDays;
            case "abs":
                Arity(call, 1, 1);
                return Math.Abs(Number(args[0], name));
            case "ceiling":
                Arity(call, 1, 1);
                return Math.Ceiling(Number(args[0], name));
            case "floor":
                Arity(call, 1, 1);
                return Math.Floor(Number(args[0], name));
            case "sqrt":
                Arity(call, 1, 1);
                var square = Number(args[0], name);
                return square < 0 ? throw new ExpressionException("sqrt needs a number of 0 or more.") : (decimal)Math.Sqrt((double)square);
            case "pow":
                Arity(call, 2, 2);
                return Power(Number(args[0], name), Number(args[1], name));
            case "round":
                Arity(call, 1, 2);
                var digits = args.Count > 1 ? Number(args[1], name) : 0;
                return digits is < 0 or > 10 || digits != Math.Floor(digits)
                    ? throw new ExpressionException("round's digits must be a whole number from 0 to 10.")
                    : Math.Round(Number(args[0], name), (int)digits, MidpointRounding.AwayFromZero);
            case "sum":
                return Checked(() => Numbers(args, name).Sum());
            case "avg":
                var averaged = Numbers(args, name);
                return averaged.Count == 0 ? throw new ExpressionException("avg needs at least one number.") : Checked(() => averaged.Average());
            case "min":
            case "max":
                var numbers = Numbers(args, name);
                return numbers.Count == 0
                    ? throw new ExpressionException($"{name} needs at least one number.")
                    : name == "min" ? numbers.Min() : numbers.Max();
            case "count":
                return (decimal)Flatten(args).Count;
            case "len":
                Arity(call, 1, 1);
                return args[0] switch
                {
                    null => 0m,
                    IReadOnlyList<object?> list => list.Count,
                    var value => (decimal)ExpressionValues.ToText(value).Length,
                };
            case "lower":
                Arity(call, 1, 1);
                return ExpressionValues.ToText(args[0]).ToLowerInvariant();
            case "upper":
                Arity(call, 1, 1);
                return ExpressionValues.ToText(args[0]).ToUpperInvariant();
            case "trim":
                Arity(call, 1, 1);
                return ExpressionValues.ToText(args[0]).Trim();
            case "concat":
                return Text(string.Concat(Flatten(args).Select(ExpressionValues.ToText)));
            case "contains":
                Arity(call, 2, 2);
                return args[0] is IReadOnlyList<object?> items
                    ? items.Any(item => AreEqual(item, args[1]))
                    : ExpressionValues.ToText(args[0]).Contains(ExpressionValues.ToText(args[1]), StringComparison.OrdinalIgnoreCase);
            default:
                Arity(call, 2, 2);
                return Format(args[0], ExpressionValues.ToText(args[1]));
        }
    }

    /// <summary>
    /// A column's value. In a row it is the cell; in a group (Calculate's group by) the scope gives the group's values
    /// as a list, which only the aggregate functions take whole.
    /// </summary>
    private object? Column(ColumnNode column) => scope.TryGetColumn(column.Table, column.Column, out var value)
        ? Normalize(value)
        : throw new ExpressionException(column.Table is null
            ? $"The column {column.Column} doesn't exist here."
            : $"The column {column.Table}.{column.Column} doesn't exist here.");

    // Outside an aggregate, a group's column must hold one value; then it is that value.
    private static object? Single(ColumnNode column, object? value)
    {
        if (value is not IReadOnlyList<object?> values)
        {
            return value;
        }

        var distinct = values.Distinct(ValueComparer.Instance).ToList();
        return distinct.Count switch
        {
            0 => null,
            1 => distinct[0],
            _ => throw new ExpressionException(
                $"{(column.Table is null ? column.Column : column.Table + "." + column.Column)} has several values in a group. Wrap it in sum, avg, min, max or count, or group by it."),
        };
    }

    // sum, avg, min, max and count over columns: a group's values, without its empty cells (as SQL does). With no value
    // left, sum and count give 0 and the others nothing.
    private object? Aggregate(CallNode call)
    {
        var values = new List<object?>();
        foreach (var argument in call.Arguments)
        {
            var value = argument is ColumnNode column ? Column(column) : Evaluate(argument);
            if (value is IReadOnlyList<object?> list)
            {
                Spend(list.Count);
                values.AddRange(list.Where(item => item is not null));
            }
            else if (value is not null)
            {
                values.Add(value);
            }
        }

        if (call.Name == "count")
        {
            return (decimal)values.Count;
        }

        var numbers = values.Select(value => Number(value, call.Name)).ToList();
        return call.Name switch
        {
            "sum" => Checked(() => numbers.Sum()),
            _ when numbers.Count == 0 => null,
            "avg" => Checked(() => numbers.Average()),
            "min" => numbers.Min(),
            _ => numbers.Max(),
        };
    }

    private static string Format(object? value, string pattern)
    {
        if (pattern.Length > MaxFormatLength)
        {
            throw new ExpressionException($"Keep format's pattern to {MaxFormatLength} characters.");
        }

        try
        {
            return value switch
            {
                DateTimeOffset date => date.ToString(pattern, CultureInfo.InvariantCulture),
                _ when TryNumber(value, out var number) => number.ToString(pattern, CultureInfo.InvariantCulture),
                _ => throw new ExpressionException("format needs a number or a date, then a pattern such as 'yyyy-MM' or '0.00'."),
            };
        }
        catch (FormatException exception)
        {
            throw new ExpressionException("format's pattern isn't valid. Try 'yyyy-MM-dd' for dates or '0.00' for numbers.", exception);
        }
    }

    private static void Arity(CallNode call, int min, int max)
    {
        var count = call.Arguments.Count;
        if (count < min || count > max)
        {
            throw new ExpressionException(min == max
                ? $"{call.Name} takes {Plural(min)}."
                : max == int.MaxValue ? $"{call.Name} takes at least {Plural(min)}." : $"{call.Name} takes {min} to {max} values.");
        }

        static string Plural(int count) => count == 1 ? "1 value" : $"{count} values";
    }

    private List<decimal> Numbers(List<object?> args, string name) => [.. Flatten(args).Select(item => Number(item, name))];

    private List<object?> Flatten(List<object?> args)
    {
        var items = new List<object?>();
        foreach (var arg in args)
        {
            if (arg is IReadOnlyList<object?> list)
            {
                Spend(list.Count);
                items.AddRange(list);
            }
            else
            {
                items.Add(arg);
            }
        }

        return items;
    }

    private static bool AreEqual(object? left, object? right) => (left, right) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        _ when TryNumber(left, out var a) && TryNumber(right, out var b) => a == b,
        (DateTimeOffset a, DateTimeOffset b) => a == b,
        (bool a, bool b) => a == b,
        (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
        _ => false,
    };

    private static int Compare(object? left, object? right, string op) => (left, right) switch
    {
        _ when TryNumber(left, out var a) && TryNumber(right, out var b) => a.CompareTo(b),
        (DateTimeOffset a, DateTimeOffset b) => a.CompareTo(b),
        (string a, string b) => string.CompareOrdinal(a, b),
        _ => throw new ExpressionException($"{op} compares two numbers, two dates or two texts."),
    };

    private static bool Truth(object? value, string op) => value switch
    {
        bool flag => flag,
        string text when bool.TryParse(text.Trim(), out var flag) => flag,
        _ => throw new ExpressionException($"{op} needs true or false."),
    };

    private static DateTimeOffset Date(object? value, string op) => value switch
    {
        DateTimeOffset date => date,
        string text when DateTimeOffset.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
        _ => throw new ExpressionException($"{op} needs a date, such as 2026-03-31."),
    };

    private static decimal Number(object? value, string op) =>
        TryNumber(value, out var number) ? number : throw new ExpressionException($"{op} needs a number.");

    private static bool TryNumber(object? value, out decimal number)
    {
        switch (value)
        {
            case decimal exact:
                number = exact;
                return true;
            case string text when decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                number = parsed;
                return true;
            default:
                number = 0;
                return false;
        }
    }

    private static decimal Checked(Func<decimal> operation)
    {
        try
        {
            return operation();
        }
        catch (OverflowException exception)
        {
            throw new ExpressionException("A number in the expression got too large.", exception);
        }
    }

    private string Text(string value) => value.Length > limits.MaxTextLength
        ? throw new ExpressionException($"The expression built a text longer than {limits.MaxTextLength} characters.")
        : value;

    private object? Normalize(object? value)
    {
        switch (value)
        {
            case null or string or bool or decimal or DateTimeOffset:
                return value is string text ? Text(text) : value;
            case int or long or short or byte or uint or ulong or ushort or sbyte:
                return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            case double or float:
                var real = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return double.IsFinite(real) && Math.Abs(real) < (double)decimal.MaxValue
                    ? (decimal)real
                    : throw new ExpressionException("A value the expression read isn't a number it can use.");
            case DateTime date:
                return new DateTimeOffset(date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : date);
            case IEnumerable items:
                var list = new List<object?>();
                foreach (var item in items)
                {
                    Spend(1);
                    list.Add(Normalize(item));
                }

                return list;
            default:
                return Text(value.ToString() ?? string.Empty);
        }
    }

    private void Spend(int operations)
    {
        _operations += operations;
        if (_operations > limits.MaxOperations)
        {
            throw new ExpressionException($"The expression took more than {limits.MaxOperations} steps.");
        }

        if (Stopwatch.GetElapsedTime(_started) > limits.MaxDuration)
        {
            throw new ExpressionException("The expression took too long.");
        }
    }

    private sealed class ValueComparer : IEqualityComparer<object?>
    {
        public static ValueComparer Instance { get; } = new();

        public new bool Equals(object? x, object? y) => AreEqual(x, y);

        public int GetHashCode(object? obj) => obj switch
        {
            null => 0,
            _ when TryNumber(obj, out var number) => number.GetHashCode(),
            _ => obj.GetHashCode(),
        };
    }
}
