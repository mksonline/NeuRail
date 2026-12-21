using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Writes tables as an Excel workbook (.xlsx, R2.14), so Spreadsheet Writer makes one without a file-format library or
/// I/O of its own. Widgets reach it through <see cref="IWidgetContext.Services"/>. It writes to the stream it is given and
/// nowhere else.
/// </summary>
public interface ISpreadsheetWriter
{
    /// <summary>Writes the tables as a workbook: one sheet per table, named after it, with the column names in the first row.</summary>
    /// <param name="tables">The tables, at least one. Text cells are written as text, never as formulas; the caller escapes them for other apps.</param>
    /// <param name="output">Where the workbook goes; left open.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the workbook is written.</returns>
    /// <exception cref="ArgumentException"><paramref name="tables"/> is empty.</exception>
    Task WriteXlsxAsync(IReadOnlyList<Table> tables, Stream output, CancellationToken cancellationToken);
}
