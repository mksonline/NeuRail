// Writes the bonus demo into a folder (Iteration 9's demo script): hr.db (a SQLite database with Employees, Departments and
// Salaries), bonus.xlsx (the bonuses of two years, on the sheet Bonus), hr_bonus.ontology.yaml (what the tables mean: a
// salary's amount is Confidential), bonus-demo.flowchemy.json (the project: Chat with only Employees linked),
// bonus-by-department.flowchemy.json (use case 1: totals, a chart, a workbook and Chat) and README.md
// (what to set up once, and the steps). No file holds a key: the project names an assistant and a database connection you create in the app.
// Usage: dotnet run scripts/make-bonus-demo.cs <folder>
#:project ../src/NeuRail.Infrastructure/NeuRail.Infrastructure.csproj
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.Infrastructure.Spreadsheets;
using NeuRail.TestKit;
using Microsoft.Data.Sqlite;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/make-bonus-demo.cs <folder>");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
// It writes README.md and more, so it takes only a new folder or one it made before.
if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !File.Exists(Path.Join(folder, BonusDemo.ProjectFile)))
{
    Console.Error.WriteLine($"{folder} holds other files. Give a new or empty folder.");
    return 2;
}

Directory.CreateDirectory(folder);
foreach (var (name, text) in BonusDemo.Files())
{
    File.WriteAllText(Path.Join(folder, name), text);
    Console.WriteLine($"Wrote {name}");
}

// The data is always the same, so a second run writes the same files again.
var database = Path.Join(folder, BonusDemo.DatabaseFile);
File.Delete(database);
using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = BonusDemo.CreateSql();
    command.ExecuteNonQuery();
}

Console.WriteLine($"Wrote {BonusDemo.DatabaseFile}");
using (var workbook = File.Create(Path.Join(folder, BonusDemo.WorkbookFile)))
{
    await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([BonusDemo.Bonuses()], workbook, CancellationToken.None);
}

Console.WriteLine($"Wrote {BonusDemo.WorkbookFile}");
Console.WriteLine($"Done: {folder}. Next: its README.md.");
return 0;
