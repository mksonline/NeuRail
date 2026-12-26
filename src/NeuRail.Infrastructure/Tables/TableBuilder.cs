using System.Globalization;
using NeuRail.Core.Data;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Turns raw rows from a CSV file or a database reader into a typed <see cref="Table"/>: it names the columns, picks
/// each column's type from a hint (a database's declared type) or from its values, converts every cell, and keeps
/// within <see cref="TableLimits"/>. A column whose values don't all fit a type becomes text, so no value is lost.
/// </summary>
internal static class TableBuilder
{
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "o"];

    /// <summary>Builds a table.</summary>
    /// <param name="name">The table's name.</param>
    /// <param name="names">The column names as the source gives them; blank and repeated names are fixed.</param>
    /// <param name="hints">A type per column when the source declares one; <see langword="null"/> to infer it from the values.</param>
    /// <param name="rows">The raw rows: text, numbers, dates, booleans, <see cref="DBNull"/> or <see langword="null"/>.</param>
    /// <param name="truncated">Whether the source had more rows.</param>
    /// <param name="total">How many rows the source had, when a cut read counted them; <see langword="null"/> when it didn't.</param>
    /// <returns>The table.</returns>
    public static Table Build(string name, IReadOnlyList<string?> names, IReadOnlyList<ColumnType?> hints, IReadOnlyList<object?[]> rows, bool truncated, long? total = null)
    {
        var count = Math.Min(names.Count, TableLimits.MaxColumns);
        var columns = new List<TableColumn>(count);
        var cells = rows.Select(_ => new object?[count]).ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var c = 0; c < count; c++)
        {
            var raw = rows.Select(row => c < row.Length ? Empty(row[c]) : null).ToList();
            var type = hints.Count > c && hints[c] is { } hint && raw.All(value => TryConvert(value, hint, out _)) ? hint : Infer(raw);
            columns.Add(new TableColumn(Unique(names[c], c, used), type));
            for (var r = 0; r < rows.Count; r++)
            {
                cells[r][c] = TryConvert(raw[r], type, out var value) ? value : null;
            }
        }

        return new Table(Table.NameFrom(name), columns, cells) { Truncated = truncated, TotalRows = truncated ? total : null };
    }

    // The most specific type every value fits: number, then date, then yes/no, else text.
    private static ColumnType Infer(List<object?> values)
    {
        var present = values.Where(value => value is not null).ToList();
        if (present.Count == 0)
        {
            return ColumnType.Text;
        }

        foreach (var type in new[] { ColumnType.Number, ColumnType.Date, ColumnType.YesNo })
        {
            if (present.All(value => TryConvert(value, type, out _)))
            {
                return type;
            }
        }

        return ColumnType.Text;
    }

    private static object? Empty(object? value) => value switch
    {
        DBNull => null,
        string text when string.IsNullOrWhiteSpace(text) => null,
        _ => value,
    };

    /// <summary>Converts a raw value to a column type; <see langword="null"/> always converts.</summary>
    internal static bool TryConvert(object? value, ColumnType type, out object? converted)
    {
        converted = null;
        if (value is null)
        {
            return true;
        }

        switch (type)
        {
            case ColumnType.Number:
                if (value is bool)
                {
                    return false;
                }

                if (value is string numberText)
                {
                    var ok = decimal.TryParse(numberText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number);
                    converted = number;
                    return ok;
                }

                if (value is double or float)
                {
                    var real = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    if (!double.IsFinite(real) || Math.Abs(real) >= (double)decimal.MaxValue)
                    {
                        return false;
                    }

                    converted = (decimal)real;
                    return true;
                }

                if (value is IConvertible && value is not (DateTime or char))
                {
                    try
                    {
                        converted = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                        return true;
                    }
                    catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException)
                    {
                        return false;
                    }
                }

                return false;
            case ColumnType.Date:
                switch (value)
                {
                    case DateTimeOffset offset:
                        converted = offset;
                        return true;
                    case DateTime date:
                        converted = new DateTimeOffset(date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : date.ToUniversalTime());
                        return true;
                    case DateOnly day:
                        converted = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                        return true;
                    case string dateText when DateTimeOffset.TryParseExact(dateText.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed):
                        converted = parsed;
                        return true;
                    default:
                        return false;
                }

            case ColumnType.YesNo:
                switch (value)
                {
                    case bool flag:
                        converted = flag;
                        return true;
                    case long or int or short or byte when Convert.ToInt64(value, CultureInfo.InvariantCulture) is 0 or 1:
                        // SQLite stores a BOOLEAN as 0 or 1; only a declared yes/no column reads numbers this way.
                        converted = Convert.ToInt64(value, CultureInfo.InvariantCulture) == 1;
                        return true;
                    case string flagText when flagText.Trim().ToLowerInvariant() is "true" or "yes" or "false" or "no":
                        converted = flagText.Trim().ToLowerInvariant() is "true" or "yes";
                        return true;
                    default:
                        return false;
                }

            default:
                var written = value switch
                {
                    byte[] bytes => $"({bytes.Length} bytes of binary data)",
                    DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                    DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
                    IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? string.Empty,
                };
                converted = written.Length > TableLimits.MaxCellLength ? string.Concat(written.AsSpan(0, TableLimits.MaxCellLength - 1), "…") : written;
                return true;
        }
    }

    /// <summary>The names a read gives a whole table's columns.</summary>
    /// <param name="names">The columns as the source writes them, in order.</param>
    /// <returns>The names, in the same order.</returns>
    public static IReadOnlyList<string> NamesOf(IReadOnlyList<string?> names)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. names.Select((name, i) => Unique(name, i, used))];
    }

    /// <summary>The name a read gives a column when no other column of the read has it.</summary>
    /// <param name="name">The column as the source writes it.</param>
    /// <returns>The name.</returns>
    public static string NameOf(string name) => Unique(name, 0, []);

    /// <summary>
    /// Whether a name only says a column's place, as a column gets whose own name has no letter a formula can use: another
    /// read of the same table may give it another number.
    /// </summary>
    /// <param name="name">The name, as a read gives it.</param>
    /// <returns><see langword="true"/> for names like <c>Column3</c>.</returns>
    public static bool IsPlace(string name) =>
        name.StartsWith("Column", StringComparison.OrdinalIgnoreCase) && name.Length > 6 && name.AsSpan(6).IndexOfAnyExcept("0123456789_") < 0;

    private static string Unique(string? raw, int index, HashSet<string> used)
    {
        // Names formulas can write: letters, digits and _, starting with a letter or _ (Unit Price → Unit_Price).
        var name = new string([.. (raw ?? string.Empty).Trim().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')]).Trim('_');
        name = name.Length == 0 ? $"Column{index + 1}" : char.IsAsciiDigit(name[0]) ? "_" + name : name;
        name = name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength] : name;
        var candidate = name;
        for (var n = 2; !used.Add(candidate); n++)
        {
            var suffix = "_" + n.ToString(CultureInfo.InvariantCulture);
            candidate = (name.Length + suffix.Length > TableLimits.MaxNameLength ? name[..(TableLimits.MaxNameLength - suffix.Length)] : name) + suffix;
        }

        return candidate;
    }
}
