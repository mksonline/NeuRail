// Writes the bonus demo into a folder (Iteration 9's and 10's demo scripts): hr.db (a SQLite database with Employees,
// Departments and Salaries), bonus.xlsx (the bonuses of two years, on the sheet Bonus), hr_bonus.ontology.yaml (what the
// tables mean: a salary's amount is Confidential), bonus-demo.flowchemy.json (the project: a Hub with only Employees
// linked), bonus-by-department.flowchemy.json (use case 1: totals, a chart, a workbook and a Conversation),
// bonus-exact.flowchemy.json (use case 1, whole: exact numbers from one Hub) and README.md (what to set up once, and the
// steps). No file holds a key: the projects name an assistant and a database connection you create in the app.
// Usage: dotnet run scripts/make-bonus-demo.cs <folder> [people]
// people: 12 unless given (the sample's people in three departments); 5000 for Iteration 10's last demo step (made-up
// people in eight departments); at most 7000.
#:project ../src/NeuRail.Infrastructure/NeuRail.Infrastructure.csproj
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.Infrastructure.Spreadsheets;
using NeuRail.TestKit;
using Microsoft.Data.Sqlite;

var people = BonusDemo.SamplePeople;
if (args.Length is < 1 or > 2 || (args.Length == 2 && (!int.TryParse(args[1], out people) || people is < 1 or > BonusDemo.MostPeople)))
{
    Console.Error.WriteLine($"Usage: dotnet run scripts/make-bonus-demo.cs <folder> [people, 1 to {BonusDemo.MostPeople}]");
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
foreach (var (name, text) in BonusDemo.Files(people))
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
    command.CommandText = BonusDemo.CreateSql(people);
    command.ExecuteNonQuery();
}

Console.WriteLine($"Wrote {BonusDemo.DatabaseFile}");
using (var workbook = File.Create(Path.Join(folder, BonusDemo.WorkbookFile)))
{
    await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([BonusDemo.Bonuses(people)], workbook, CancellationToken.None);
}

Console.WriteLine($"Wrote {BonusDemo.WorkbookFile}");
Console.WriteLine($"Done: {folder}, for {people} people. Next: its README.md.");
return 0;
