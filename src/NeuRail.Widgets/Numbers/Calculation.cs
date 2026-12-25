using NeuRail.Core.Data;
using NeuRail.Core.Expressions;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Numbers;

/// <summary>
/// One run of Calculate: it matches the tables in order, groups the rows, evaluates the formulas within a budget, and
/// builds the result table. Every failure is a <see cref="WidgetException"/> that names the formula, the match or the
/// column.
/// </summary>
internal sealed class Calculation
{
    /// <summary>The id of Calculate's Formulas property, which a formula's failure names (R7.12, DEC-157).</summary>
    public const string FormulasProperty = "formulas";

    /// <summary>The most formula evaluations one run may make (rows or groups times formulas).</summary>
    public const int MaxEvaluations = 200_000;

    private readonly List<(string Name, Table Table)> _tables;
    private readonly List<((string Table, string Column) Left, (string Table, string Column) Right)> _matches;
    private readonly JoinKind _join;
    private readonly List<(string? Table, string Column)> _keys;
    private readonly List<(string Column, Expression Formula)> _formulas;
    private readonly List<string> _formulaTexts;
    private readonly CancellationToken _cancellationToken;

    /// <summary>Prepares a run.</summary>
    /// <exception cref="WidgetException">Two tables share a name, or a formula can't be read.</exception>
    public Calculation(
        List<(string Name, Table Table)> tables,
        List<((string Table, string Column) Left, (string Table, string Column) Right)> matches,
        JoinKind join,
        List<(string? Table, string Column)> keys,
        List<(string Column, string Formula)> formulas,
        CancellationToken cancellationToken)
    {
        var duplicate = tables.GroupBy(table => table.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new WidgetException($"Two tables are named {duplicate.Key}.", "Give each linked table its own input name (\"+ input\" on the card), or its own table name.");
        }

        _tables = tables;
        _matches = matches;
        _join = join;
        _keys = keys;
        _formulas = [.. formulas.Select(pair => (pair.Column, Parse(pair.Column, pair.Formula)))];
        _formulaTexts = [.. formulas.Select(pair => pair.Formula)];
        _cancellationToken = cancellationToken;
    }

    /// <summary>Reads <c>Table.column = Other.column</c>.</summary>
    /// <returns>The two columns, or <see langword="null"/> when the line isn't a match.</returns>
    public static ((string Table, string Column) Left, (string Table, string Column) Right)? ParseMatch(string line)
    {
        var sides = line.Split('=', StringSplitOptions.TrimEntries);
        return sides.Length == 2 && ParseColumn(sides[0]) is { Table: { } leftTable } left && ParseColumn(sides[1]) is { Table: { } rightTable } right
            && !string.Equals(leftTable, rightTable, StringComparison.OrdinalIgnoreCase)
            ? ((leftTable, left.Column), (rightTable, right.Column))
            : null;
    }

    /// <summary>Reads <c>column</c> or <c>Table.column</c>.</summary>
    /// <returns>The table (or <see langword="null"/>) and the column, or <see langword="null"/> when the text isn't a column.</returns>
    public static (string? Table, string Column)? ParseColumn(string text)
    {
        var parts = text.Trim().Split('.');
        return parts switch
        {
            [var column] when ReferenceNames.IsValid(column) => (null, column),
            [var table, var column] when ReferenceNames.IsValid(table) && ReferenceNames.IsValid(column) => (table, column),
            _ => null,
        };
    }

    /// <summary>Runs the calculation.</summary>
    /// <param name="name">The result table's name.</param>
    /// <returns>The result.</returns>
    public Table Run(string name)
    {
        var rows = Match();
        var budget = (long)(_keys.Count > 0 ? Math.Min(rows.Count, TableLimits.MaxRows) : rows.Count) * _formulas.Count;
        if (budget > MaxEvaluations)
        {
            throw new WidgetException(
                $"Calculate would evaluate {budget:N0} formulas ({rows.Count:N0} rows × {_formulas.Count} formulas); one run evaluates at most {MaxEvaluations:N0}.",
                "Read fewer rows, group them, or use fewer formulas.");
        }

        return _keys.Count > 0 ? Grouped(name, rows) : Rows(name, rows);
    }

    // Each matched row holds one source row per table (null for a table a left match found nothing in).
    private List<IReadOnlyList<object?>?[]> Match()
    {
        var used = new List<int> { 0 };
        var rows = _tables[0].Table.Rows.Select(row => Row(0, row)).ToList();
        foreach (var match in _matches)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var (inside, outside) = Index(match.Left.Table) is var left && used.Contains(left)
                ? (match.Left, match.Right)
                : (match.Right, match.Left);
            var inIndex = Index(inside.Table);
            var outIndex = Index(outside.Table);
            if (inIndex < 0 || outIndex < 0 || !used.Contains(inIndex) || used.Contains(outIndex))
            {
                throw new WidgetException(
                    $"The match {match.Left.Table}.{match.Left.Column} = {match.Right.Table}.{match.Right.Column} needs one table already matched and one new table.",
                    $"Match the tables in order, starting from {_tables[0].Name}. Linked tables: {string.Join(", ", _tables.Select(table => table.Name))}.");
            }

            var inColumn = ColumnOf(inIndex, inside.Column);
            var outColumn = ColumnOf(outIndex, outside.Column);
            var lookup = _tables[outIndex].Table.Rows
                .Where(row => Key(row[outColumn]) is not null)
                .ToLookup(row => Key(row[outColumn])!, StringComparer.OrdinalIgnoreCase);
            var next = new List<IReadOnlyList<object?>?[]>();
            foreach (var row in rows)
            {
                var key = row[inIndex] is { } source ? Key(source[inColumn]) : null;
                var found = key is null ? [] : lookup[key].ToList();
                if (found.Count == 0 && _join == JoinKind.Left)
                {
                    next.Add(row);
                }

                foreach (var other in found)
                {
                    var joined = (IReadOnlyList<object?>?[])row.Clone();
                    joined[outIndex] = other;
                    next.Add(joined);
                    if (next.Count > TableLimits.MaxRows)
                    {
                        throw new WidgetException(
                            $"Matching {_tables[outIndex].Name} gives more than {TableLimits.MaxRows:N0} rows.",
                            "Check that the match uses a column that identifies rows, such as an id, or read fewer rows.");
                    }
                }
            }

            rows = next;
            used.Add(outIndex);
        }

        var unmatched = Enumerable.Range(0, _tables.Count).Where(index => !used.Contains(index)).Select(index => _tables[index].Name).ToList();
        return unmatched.Count == 0
            ? rows
            : throw new WidgetException(
                $"{string.Join(", ", unmatched)} isn't matched to {_tables[0].Name}.",
                $"Add a match such as {_tables[0].Name}.id = {unmatched[0]}.id, or unlink the table.");
    }

    private IReadOnlyList<object?>?[] Row(int index, IReadOnlyList<object?> row)
    {
        var cells = new IReadOnlyList<object?>?[_tables.Count];
        cells[index] = row;
        return cells;
    }

    private Table Rows(string name, List<IReadOnlyList<object?>?[]> rows)
    {
        // Every column of every table, named Table_column where two tables share a column name; then the formulas.
        var sources = new List<(int Table, int Column, string Name, ColumnType Type, Sensitivity? Sensitivity)>();
        var shared = _tables.SelectMany(table => table.Table.Columns.Select(column => column.Name))
            .GroupBy(column => column, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var t = 0; t < _tables.Count; t++)
        {
            for (var c = 0; c < _tables[t].Table.Columns.Count; c++)
            {
                var column = _tables[t].Table.Columns[c];
                sources.Add((t, c, shared.Contains(column.Name) ? $"{_tables[t].Name}_{column.Name}" : column.Name, column.Type, column.Sensitivity));
            }
        }

        var values = new List<object?[]>(rows.Count);
        for (var r = 0; r < rows.Count; r++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var computed = Evaluate(new RowScope(this, rows[r], null), $"row {r + 1}");
            values.Add([.. sources.Select(source => rows[r][source.Table]?[source.Column]), .. computed]);
        }

        return Build(name, [.. sources.Select(source => (source.Name, (ColumnType?)source.Type, source.Sensitivity))], values);
    }

    private Table Grouped(string name, List<IReadOnlyList<object?>?[]> rows)
    {
        var keys = _keys.Select(key => Resolve(key.Table, key.Column) ?? throw new WidgetException(
            $"Group by: there is no column {Describe(key.Table, key.Column)}.",
            $"Pick a column of {string.Join(", ", _tables.Select(table => table.Name))}.")).ToList();
        var groups = rows
            .GroupBy(row => string.Join('\u001f', keys.Select(key => Key(row[key.Table]?[key.Column]) ?? string.Empty)), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var values = new List<object?[]>(groups.Count);
        foreach (var group in groups)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var members = group.ToList();
            var first = members[0];
            var computed = Evaluate(new RowScope(this, first, members), $"the group {string.Join(", ", keys.Select(key => Table.CellText(first[key.Table]?[key.Column])))}");
            values.Add([.. keys.Select(key => first[key.Table]?[key.Column]), .. computed]);
        }

        var names = keys.Select((key, i) => (_keys[i].Column, (ColumnType?)_tables[key.Table].Table.Columns[key.Column].Type, _tables[key.Table].Table.Columns[key.Column].Sensitivity)).ToList();
        return Build(name, names, values);
    }

    private object?[] Evaluate(RowScope scope, string where)
    {
        var computed = new object?[_formulas.Count];
        for (var f = 0; f < _formulas.Count; f++)
        {
            var (column, formula) = _formulas[f];
            try
            {
                computed[f] = formula.Evaluate(scope);
            }
            catch (ExpressionException exception)
            {
                throw new WidgetException($"Formula {column}, in {where}: {exception.Message}", "Correct the formula, or the rows it reads.", exception) { Property = FormulasProperty };
            }

            if (computed[f] is IReadOnlyList<object?>)
            {
                throw new WidgetException($"Formula {column}, in {where}, gives a list, not one value.", "Wrap the column in sum, avg, min, max or count.") { Property = FormulasProperty };
            }

            scope.Computed[column] = computed[f];
        }

        return computed;
    }

    // Columns of the source tables keep their types and sensitivity; a formula's column takes the type its values share,
    // else text, and is Confidential when its formula names a Confidential column (redaction at the source, DEC-079).
    private Table Build(string name, List<(string Name, ColumnType? Type, Sensitivity? Sensitivity)> sources, List<object?[]> values)
    {
        var columns = sources.Select(source => new TableColumn(source.Name, source.Type ?? ColumnType.Text) { Sensitivity = source.Sensitivity }).ToList();
        var secret = _tables.SelectMany(table => table.Table.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name))
            .Concat(sources.Where(source => source.Sensitivity == Sensitivity.Confidential).Select(source => source.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var f = 0; f < _formulas.Count; f++)
        {
            var index = sources.Count + f;
            var types = values.Select(row => Table.TypeOf(row[index])).OfType<ColumnType>().Distinct().ToList();
            var type = types.Count == 1 ? types[0] : ColumnType.Text;
            if (types.Count > 1)
            {
                values.ForEach(row => row[index] = row[index] is null ? null : Table.CellText(row[index]));
            }

            var formulaColumn = _formulas[f].Column;
            if (columns.Any(column => string.Equals(column.Name, formulaColumn, StringComparison.OrdinalIgnoreCase)))
            {
                throw new WidgetException($"The formula {formulaColumn} has the name of a column the tables already have.", "Give the formula another name.") { Property = FormulasProperty };
            }

            var words = System.Text.RegularExpressions.Regex.Split(_formulaTexts[f], @"[^\w]+");
            columns.Add(new TableColumn(formulaColumn, type) { Sensitivity = words.Any(secret.Contains) ? Sensitivity.Confidential : null });
        }

        try
        {
            return new Table(name, columns, values.Select(row => (IReadOnlyList<object?>)[.. row.Select(Fit)]).ToList());
        }
        catch (ArgumentException exception)
        {
            throw new WidgetException($"The result isn't a table NeuRail can hold: {exception.Message}", "Read fewer rows or columns.", exception);
        }
    }

    private static object? Fit(object? value) => value is string text && text.Length > TableLimits.MaxCellLength
        ? string.Concat(text.AsSpan(0, TableLimits.MaxCellLength - 1), "…")
        : value;

    private static Expression Parse(string column, string formula)
    {
        try
        {
            return Expression.Parse(formula, ExpressionOptions.Columns);
        }
        catch (ExpressionException exception)
        {
            throw new WidgetException($"Formula {column}: {exception.Message}", "Correct the formula.", exception) { Property = FormulasProperty };
        }
    }

    private int Index(string table) => _tables.FindIndex(item => string.Equals(item.Name, table, StringComparison.OrdinalIgnoreCase));

    private int ColumnOf(int table, string column) => _tables[table].Table.IndexOf(column) is var index and >= 0
        ? index
        : throw new WidgetException(
            $"{_tables[table].Name} has no column {column}.",
            $"Its columns: {string.Join(", ", _tables[table].Table.Columns.Select(item => item.Name))}.");

    /// <summary>Finds a column by table (when given) or by name alone, which must then be in one table only.</summary>
    private (int Table, int Column)? Resolve(string? table, string column)
    {
        if (table is not null)
        {
            var index = Index(table);
            if (index < 0)
            {
                return null;
            }

            var c = _tables[index].Table.IndexOf(column);
            return c < 0 ? null : (index, c);
        }

        var found = Enumerable.Range(0, _tables.Count)
            .Select(t => (Table: t, Column: _tables[t].Table.IndexOf(column)))
            .Where(item => item.Column >= 0)
            .ToList();
        return found.Count switch
        {
            0 => null,
            1 => found[0],
            _ => throw new WidgetException(
                $"The column {column} is in {string.Join(" and ", found.Select(item => _tables[item.Table].Name))}.",
                $"Write it with its table, such as {_tables[found[0].Table].Name}.{column}."),
        };
    }

    private static string Describe(string? table, string column) => table is null ? column : table + "." + column;

    // Match and group keys: the value as text, trimmed; matching ignores case. An empty cell never matches.
    private static string? Key(object? value) => value is null ? null : Table.CellText(value).Trim() is { Length: > 0 } key ? key : null;


    /// <summary>What a formula reads: the row's (or group's) columns and the formulas before it.</summary>
    private sealed class RowScope(Calculation calculation, IReadOnlyList<object?>?[] row, List<IReadOnlyList<object?>?[]>? group) : IExpressionScope
    {
        public Dictionary<string, object?> Computed { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool TryGetVariable(string name, out object? value)
        {
            value = null;
            return false;
        }

        public bool TryGetStep(string step, string field, out object? value)
        {
            value = null;
            return false;
        }

        public bool TryGetColumn(string? table, string column, out object? value)
        {
            if (table is null && Computed.TryGetValue(column, out value))
            {
                return true;
            }

            if (calculation.Resolve(table, column) is not { } found)
            {
                value = null;
                return false;
            }

            value = group is null
                ? row[found.Table]?[found.Column]
                : (object)group.Select(member => member[found.Table]?[found.Column]).ToList();
            return true;
        }
    }
}
