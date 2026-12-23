// Writes the people example of the ontology demos into a folder: hr.db (one Employees table with no key declared),
// hr-60.db (the same with 60 rows, enough for Check on data to suggest things),
// people.csv (the same rows), hr.ontology.yaml (what a person sees in it) and big.ontology.yaml (150 things and 300 links,
// to try the graph's speed). Point a document store at the folder,
// offer .db and .csv in it, add a SQLite database credential named hr-db for hr.db, and follow the demo in the M18.1 plan.
// Usage: dotnet run scripts/make-ontology-demo.cs <folder>
#:project ../src/NeuRail.Infrastructure/NeuRail.Infrastructure.csproj
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.TestKit;
using NeuRail.TestKit.Ontology;
using Microsoft.Data.Sqlite;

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
Write("hr.ontology.yaml", path => File.WriteAllText(path, Fixtures.ReadOntology("hr.ontology.yaml")));
Write("big.ontology.yaml", path => File.WriteAllText(path, BigOntology.Yaml(150, 300)));
Console.WriteLine($"Done: {folder}.");
return 0;

static void WriteDb(string path, int rows)
{
    using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = HrSample.CreateSql(rows);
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
