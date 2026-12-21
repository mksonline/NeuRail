using NeuRail.Core.Services;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>A cell value with a number format, or a formula with or without its cached value.</summary>
internal sealed record Cell(object? Value, string? Format = null, bool Formula = false);

/// <summary>Workbooks built in code for the Presentation tests, read back by <see cref="FakeWorkbookReader"/>.</summary>
internal static class Books
{
    /// <summary>A sheet from rows of values (null = empty cell, <see cref="Cell"/> for formats and formulas) and merged areas such as <c>A1:A2</c>.</summary>
    public static WorkbookSheet Sheet(string name, IEnumerable<object?[]> rows, params string[] merged)
    {
        var cells = new List<WorkbookCell>();
        var r = 0;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                switch (row[c])
                {
                    case null:
                        break;
                    case Cell cell:
                        cells.Add(new WorkbookCell(r, c, cell.Value, cell.Format) { Formula = cell.Formula });
                        break;
                    case var value:
                        cells.Add(new WorkbookCell(r, c, value));
                        break;
                }
            }

            r++;
        }

        return new WorkbookSheet(name, cells, [.. merged.Select(area => CellArea.TryParse(area, out var parsed) ? parsed : throw new ArgumentException(area))]);
    }

    /// <summary>A workbook of sheets.</summary>
    public static Workbook Book(string fileName, params WorkbookSheet[] sheets) => new(fileName, sheets, [], []);

    /// <summary>
    /// Sales.xlsx: a title row and a blank row, then Quarter, Region Name, Orders and Margin % merged over two header rows
    /// with Revenue over Actual and Target, two quarters × two regions, and a Grand total row.
    /// </summary>
    public static Workbook Sales(bool uncached = false)
    {
        var rows = new List<object?[]>
        {
            new object?[] { "Sales 2026" },
            Array.Empty<object?>(),
            new object?[] { "Quarter", "Region Name", "Orders", "Revenue", null, "Margin %" },
            new object?[] { null, null, null, "Actual", "Target", null },
        };
        decimal[][] values = [[10m, 100m, 90m, 0.2m], [30m, 300m, 280m, 0.4m], [20m, 200m, 210m, 0.3m], [20m, 220m, 200m, 0.5m]];
        string[] quarters = ["Q1", "Q1", "Q2", "Q2"];
        string[] regions = ["Ontario", "Quebec", "Ontario", "Quebec"];
        for (var i = 0; i < values.Length; i++)
        {
            rows.Add([quarters[i], regions[i], values[i][0], new Cell(values[i][1], "$#,##0"), new Cell(values[i][2], "$#,##0"),
                new Cell(uncached && i == 3 ? null : values[i][3], "0%", Formula: true)]);
        }

        rows.Add(["Grand total", null, 80m, new Cell(820m, "$#,##0", Formula: true), null, null]);
        return Book("Sales.xlsx", Sheet("Orders", rows, "A3:A4", "B3:B4", "C3:C4", "D3:E3", "F3:F4"));
    }

    /// <summary>Budget.xlsx: Workstream, Quarter (with the year), Planned; quarters Q1–Q3, two workstreams each; an Excel Table and a defined name.</summary>
    public static Workbook Budget()
    {
        var rows = new List<object?[]> { new object?[] { "Workstream", "Quarter", "Planned" } };
        foreach (var quarter in new[] { "Q1 2026", "Q2 2026", "Q3 2026" })
        {
            rows.Add(["Platform", quarter, 50m]);
            rows.Add(["Data", quarter, 25m]);
        }

        var sheet = Sheet("Budget", rows);
        return new Workbook("Budget.xlsx", [sheet], [new WorkbookArea("BudgetTable", "Budget", new CellArea(0, 0, 6, 2))], [new WorkbookArea("Plan", "Budget", new CellArea(0, 1, 6, 2))]);
    }
}

/// <summary>An <see cref="IWorkbookReader"/> that returns the code-built workbook for each file name.</summary>
internal sealed class FakeWorkbookReader : IWorkbookReader
{
    public Dictionary<string, Workbook> Books { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Reads { get; private set; }

    public IReadOnlyList<string> Extensions { get; } = [".xlsx", ".xlsm", ".csv"];

    public Task<Workbook> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult(Books[fileName]);
    }
}
