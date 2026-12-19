namespace NeuRail.Core.Expressions;

/// <summary>
/// The names an expression can read while it is evaluated. Implementations return values as the evaluator knows them:
/// <see langword="null"/>, <see cref="string"/>, <see cref="bool"/>, <see cref="decimal"/> (or any other number, which is
/// converted), <see cref="DateTimeOffset"/>, or a list of those.
/// </summary>
public interface IExpressionScope
{
    /// <summary>The time <c>now()</c> and <c>today()</c> read; the system clock unless a scope says otherwise.</summary>
    DateTimeOffset Now => DateTimeOffset.UtcNow;

    /// <summary>Reads a variable, written <c>$var:Name</c>.</summary>
    /// <param name="name">The variable's name, as written after <c>$var:</c>.</param>
    /// <param name="value">The variable's value when it exists.</param>
    /// <returns>Whether the variable exists.</returns>
    bool TryGetVariable(string name, out object? value);

    /// <summary>Reads a step's result, written <c>steps.&lt;label&gt;.&lt;field&gt;</c>.</summary>
    /// <param name="step">The widget's label or id.</param>
    /// <param name="field">The output port's id.</param>
    /// <param name="value">The result when the step has run and has that output.</param>
    /// <returns>Whether the result exists.</returns>
    bool TryGetStep(string step, string field, out object? value);

    /// <summary>Reads a loop value: <c>item</c>, <c>index</c> or <c>round</c>. None exists outside a loop.</summary>
    /// <param name="name">The word, in lower case.</param>
    /// <param name="value">Its value inside a loop.</param>
    /// <returns>Whether the value exists here.</returns>
    bool TryGetLoopValue(string name, out object? value)
    {
        value = null;
        return false;
    }

    /// <summary>Reads a column of the current row, in formulas parsed with <see cref="ExpressionOptions.Columns"/>. None exists elsewhere.</summary>
    /// <param name="table">The table's name when written as <c>Table.column</c>; otherwise <see langword="null"/>.</param>
    /// <param name="column">The column's name.</param>
    /// <param name="value">Its value in the current row.</param>
    /// <returns>Whether the column exists here.</returns>
    bool TryGetColumn(string? table, string column, out object? value)
    {
        value = null;
        return false;
    }
}
