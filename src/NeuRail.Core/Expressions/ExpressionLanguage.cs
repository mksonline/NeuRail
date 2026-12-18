namespace NeuRail.Core.Expressions;

/// <summary>
/// The facts of the expression language that the editor's check and the engine's evaluator share (R1.49, DEC-046):
/// its length limit and the allow-listed functions.
/// </summary>
public static class ExpressionLanguage
{
    /// <summary>The longest expression, in characters.</summary>
    public const int MaxLength = 1000;

    /// <summary>The deepest nesting of parentheses, calls and operators an expression may have.</summary>
    public const int MaxDepth = 64;

    /// <summary>The functions an expression may call, ignoring case. Nothing else can be called.</summary>
    public static IReadOnlySet<string> Functions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "abs", "avg", "ceiling", "coalesce", "concat", "contains", "count", "day", "days", "floor", "format", "if", "len", "lower", "max",
        "min", "month", "now", "pow", "round", "sqrt", "sum", "today", "trim", "upper", "year",
    };

    /// <summary>The plain words an expression knows besides functions: loop values and literals.</summary>
    public static IReadOnlySet<string> Words { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "item", "index", "round", "true", "false", "null",
    };
}
