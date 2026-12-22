using System.Globalization;
using System.Text;

namespace NeuRail.TestKit.Ontology;

/// <summary>One row of <see cref="HrSample"/>'s <c>Employees</c> table.</summary>
/// <param name="EmpID">The employee's number.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Designation">The job title.</param>
/// <param name="Salary">The yearly salary.</param>
/// <param name="MgrID">The manager's number; <see langword="null"/> for the one at the top.</param>
public sealed record HrEmployee(int EmpID, string FirstName, string LastName, string Designation, decimal Salary, int? MgrID);

/// <summary>
/// The data behind <c>hr.ontology.yaml</c>: one <c>Employees</c> table whose structure says nothing, since no key is
/// declared. Always the same rows: one person at the top, Priya Shah as the manager of three, and four designations.
/// Data only; a test runs <see cref="CreateSql"/> with the SQLite it already has.
/// </summary>
public static class HrSample
{
    private static readonly HrEmployee[] First =
    [
        new(101, "Elena", "Rossi", "Director", 145_000m, null),
        new(102, "Priya", "Shah", "Manager", 98_000m, 101),
        new(103, "Tom", "Becker", "Manager", 96_500m, 101),
        new(104, "Ana", "Lima", "Engineer", 74_000m, 102),
        new(105, "Bo", "Chen", "Engineer", 71_250m, 102),
        new(106, "Cara", "Novak", "Analyst", 63_000m, 102),
        new(107, "David", "Okoro", "Engineer", 79_900m, 103),
        new(108, "Eva", "Lindt", "Analyst", 61_400m, 103),
        new(109, "Finn", "Moreau", "Engineer", 70_100m, 107),
        new(110, "Gita", "Rao", "Analyst", 60_800m, 107),
        new(111, "Hugo", "Silva", "Engineer", 72_300m, 103),
        new(112, "Iris", "Jansen", "Analyst", 62_150m, 111),
    ];

    /// <summary>The rows.</summary>
    /// <param name="count">How many, at least 12.</param>
    /// <returns>The rows, in number order; each manager comes before their people.</returns>
    public static IReadOnlyList<HrEmployee> Rows(int count = 12)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, First.Length);
        return
        [
            .. First,
            .. Enumerable.Range(First.Length, count - First.Length).Select(i => new HrEmployee(
                101 + i,
                First[i % 12].FirstName,
                First[((i / 12) + i) % 12].LastName + (i / 12).ToString(CultureInfo.InvariantCulture),
                i % 2 == 0 ? "Engineer" : "Analyst",
                60_000m + (i * 137m),
                (i % 3) switch { 0 => 103, 1 => 107, _ => 111 })),
        ];
    }

    /// <summary>The SQLite statements that make and fill <c>Employees</c>, with no primary or foreign key.</summary>
    /// <param name="count">How many rows.</param>
    /// <returns>The statements.</returns>
    public static string CreateSql(int count = 12)
    {
        var sql = new StringBuilder("CREATE TABLE Employees (EmpID INTEGER, FirstName TEXT, LastName TEXT, Designation TEXT, Salary NUMERIC, MgrID INTEGER);\n");
        foreach (var row in Rows(count))
        {
            sql.Append(CultureInfo.InvariantCulture, $"INSERT INTO Employees VALUES ({row.EmpID}, '{row.FirstName}', '{row.LastName}', '{row.Designation}', {row.Salary}, {row.MgrID?.ToString(CultureInfo.InvariantCulture) ?? "NULL"});\n");
        }

        return sql.ToString();
    }

    /// <summary>The same rows as <c>people.csv</c>.</summary>
    /// <param name="count">How many rows.</param>
    /// <returns>The file's text.</returns>
    public static string Csv(int count = 12)
    {
        var csv = new StringBuilder("EmpID,FirstName,LastName,Designation,Salary,MgrID\n");
        foreach (var row in Rows(count))
        {
            csv.Append(CultureInfo.InvariantCulture, $"{row.EmpID},{row.FirstName},{row.LastName},{row.Designation},{row.Salary},{row.MgrID}\n");
        }

        return csv.ToString();
    }
}
