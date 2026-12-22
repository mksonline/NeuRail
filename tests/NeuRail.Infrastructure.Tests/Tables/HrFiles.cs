using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit.Ontology;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary><see cref="HrSample"/> as a SQLite file, and its ontology as the tests save it.</summary>
internal static class HrFiles
{
    /// <summary>The <c>hr.ontology.yaml</c> fixture: Employee and Designation, both on <c>Employees</c>, confirmed.</summary>
    public static OntologyDocument Ontology { get; } = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

    /// <summary>The same ontology with both things on another source and table, such as a CSV file in a store.</summary>
    public static OntologyDocument On(string source, string table) => Ontology with
    {
        Classes = new(Ontology.Classes.Select(pair => KeyValuePair.Create(
            pair.Key,
            pair.Value.WithAnnotation(OntologyAnnotations.Source, source).WithAnnotation(OntologyAnnotations.Table, table)))),
    };

    /// <summary>The ontology with one slot changed.</summary>
    public static OntologyDocument With(this OntologyDocument document, string slot, Func<OntologySlot, OntologySlot> change) =>
        document with { Slots = document.Slots.SetItem(slot, change(document.Slots[slot])) };

    /// <summary>A SQLite database made by a script, as bytes.</summary>
    public static byte[] Db(string? sql = null)
    {
        var path = Path.Combine(Path.GetTempPath(), "neurail-tests", Guid.NewGuid().ToString("N") + ".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql ?? HrSample.CreateSql();
                command.ExecuteNonQuery();
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Saves an ontology in the test workspace.</summary>
    public static async Task SaveAsync(TestHost host, string name, OntologyDocument document, CancellationToken cancellationToken)
    {
        await using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Ontologies.Add(new OntologyRecord { Name = name, Document = OntologySerializer.Write(document with { Name = name }, OntologyFormat.Yaml) });
        await db.SaveChangesAsync(cancellationToken);
    }
}
