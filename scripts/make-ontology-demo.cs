// Writes the people example of the ontology demos into a folder: hr.db (one Employees table with no key declared),
// hr-60.db (the same with 60 rows, enough for Check on data to suggest things),
// people.csv (the same rows), hr.ontology.yaml (what a person sees in it) and big.ontology.yaml (150 things and 300 links,
// to try the graph's speed). For what NeuRail finds out by itself (M19): staff.db (Employees with a key, an Email column and a
// contact column that only its values give away), staff-changed.db (the same after a schema change: Grade is new, Designation
// is gone; copy it over staff.db), staff-retyped.db (contact holds whole numbers and Grade is new: what you said about contact still
// counts, and the run reminds you to look at it) and contacts.csv. For a joined table (M21): photos/101.jpg to photos/111.jpg, a picture for everyone but 112. Point a document store at the folder,
// offer .db, .csv and .jpg in it with its subfolders, add a SQLite database credential named hr-db for hr.db, and follow the demo in the M18.1 plan.
// Usage: dotnet run scripts/make-ontology-demo.cs <folder>
#:project ../src/NeuRail.Infrastructure/NeuRail.Infrastructure.csproj
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.TestKit;
using NeuRail.TestKit.Ontology;
using Microsoft.Data.Sqlite;
using SkiaSharp;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/make-ontology-demo.cs <folder>");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
Directory.CreateDirectory(folder);
Write("hr.db", path => WriteDb(path, 12));
Write("hr-60.db", path => WriteDb(path, 60));
Write("people.csv", path => File.WriteAllText(path, HrSample.Csv()));
Write("staff.db", path => WriteStaff(path, "Designation"));
Write("staff-changed.db", path => WriteStaff(path, "Grade"));
Write("staff-retyped.db", path => WriteStaff(path, "Designation", isRetyped: true));
Write("contacts.csv", path => File.WriteAllLines(path, ["name,contact", .. HrSample.Rows().Select(each => $"{each.FirstName},{Email(each)}")]));
Directory.CreateDirectory(Path.Join(folder, "photos"));
foreach (var each in HrSample.Rows().Where(each => each.EmpID != 112))
{
    Write($"photos/{each.EmpID}.jpg", path => WritePhoto(path, each));
}

Write("hr.ontology.yaml", path => File.WriteAllText(path, Fixtures.ReadOntology("hr.ontology.yaml")));
Write("big.ontology.yaml", path => File.WriteAllText(path, BigOntology.Yaml(150, 300)));
Console.WriteLine($"Done: {folder}.");
return 0;

static void WriteDb(string path, int rows) => Run(path, HrSample.CreateSql(rows));

// A plain face on a colour of its own.
static void WritePhoto(string path, HrEmployee each)
{
    using var picture = new SKBitmap(160, 160);
    using (var canvas = new SKCanvas(picture))
    using (var paint = new SKPaint { IsAntialias = true })
    {
        canvas.Clear(SKColor.FromHsl(each.EmpID * 47 % 360, 45, 70));
        paint.Color = SKColors.White;
        canvas.DrawCircle(80, 62, 30, paint);
        canvas.DrawOval(80, 150, 56, 46, paint);
    }

    using var file = File.Create(path);
    picture.Encode(file, SKEncodedImageFormat.Jpeg, 85);
}

static string Email(HrEmployee each) => $"{each.FirstName}.{each.LastName}@example.com".ToLowerInvariant();

// The rows of HrSample; its names and titles hold no quotes.
static void WriteStaff(string path, string title, bool isRetyped = false) => Run(path, $"""
    CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, FirstName TEXT NOT NULL, {title} TEXT, Email TEXT, contact {(isRetyped ? "INTEGER" : "TEXT")}, MgrID INTEGER REFERENCES Employees(EmpID){(isRetyped ? ", Grade TEXT" : string.Empty)});
    {string.Join('\n', HrSample.Rows().Select(each => $"INSERT INTO Employees VALUES ({each.EmpID}, '{each.FirstName}', '{each.Designation}', '{Email(each)}', {(isRetyped ? $"{5_550_100 + each.EmpID}" : $"'{Email(each)}'")}, {each.MgrID?.ToString() ?? "NULL"}{(isRetyped ? ", 'B'" : string.Empty)});"))}
    """);

static void Run(string path, string sql)
{
    using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = sql;
    command.ExecuteNonQuery();
}

void Write(string name, Action<string> write)
{
    var path = Path.Join(folder, name);
    if (File.Exists(path))
    {
        Console.WriteLine($"Kept {name} (already there).");
        return;
    }

    write(path);
    Console.WriteLine($"Wrote {name}.");
}
