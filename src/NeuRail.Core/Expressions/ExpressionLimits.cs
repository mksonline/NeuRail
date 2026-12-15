namespace NeuRail.Core.Expressions;

/// <summary>The limits one evaluation keeps to; an evaluation that goes past one stops with an <see cref="ExpressionException"/>.</summary>
public sealed record ExpressionLimits
{
    /// <summary>The limits the engine uses.</summary>
    public static ExpressionLimits Default { get; } = new();

    /// <summary>The most operations, calls and list items one evaluation may handle.</summary>
    public int MaxOperations { get; init; } = 10_000;

    /// <summary>The longest text an evaluation may build, in characters.</summary>
    public int MaxTextLength { get; init; } = 100_000;

    /// <summary>The longest time one evaluation may take.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromSeconds(1);
}
