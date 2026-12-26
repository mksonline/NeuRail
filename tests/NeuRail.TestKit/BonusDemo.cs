using System.Globalization;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.TestKit.Ontology;

namespace NeuRail.TestKit;

/// <summary>
/// The files of the bonus demo (Iteration 9's and Iteration 10's demo scripts): a database with Employees, Departments
/// and Salaries, a workbook with the bonuses, the ontology that says what they mean (a salary's amount is Confidential)
/// and three projects: a Conversation that reads only the tables linked to its Hub (Salaries is added and linked by hand
/// in step 1), the total bonus by department with Calculate, and the same from one Hub (use case 1, whole: exact totals
/// in the Conversation, and a chart and a workbook with no model). <c>scripts/make-bonus-demo.cs</c> writes them into a
/// folder, with twelve people or with as many as it is told, such as 5,000. No file holds a key: the projects' agent
/// names an assistant the owner creates.
/// </summary>
public static class BonusDemo
{
    /// <summary>The name of the project file.</summary>
    public const string ProjectFile = "bonus-demo.flowchemy.json";

    /// <summary>The name of the SQLite file.</summary>
    public const string DatabaseFile = "hr.db";

    /// <summary>The name of the workbook, with one sheet, <see cref="BonusSheet"/>.</summary>
    public const string WorkbookFile = "bonus.xlsx";

    /// <summary>The workbook's sheet.</summary>
    public const string BonusSheet = "Bonus";

    /// <summary>The name of the ontology file, to import on the Ontologies page.</summary>
    public const string OntologyFile = "hr_bonus.ontology.yaml";

    /// <summary>The name the ontology has in the workspace.</summary>
    public const string OntologyName = "hr_bonus";

    /// <summary>The name of the document store that points at the demo folder.</summary>
    public const string StoreName = "Bonus";

    /// <summary>The name of the database credential for <see cref="DatabaseFile"/>.</summary>
    public const string DatabaseCredential = "hr-db";

    /// <summary>The name of the assistant Chat uses, for example a local Ollama.</summary>
    public const string ModelAssistant = "Local model";

    /// <summary>The model Chat names. Change it on the widget to one you have.</summary>
    public const string Model = "llama3.2";

    /// <summary>The id of the workflow of demo step 1, Chat with only Employees linked: the project's main workflow, the one the editor opens.</summary>
    public const string LinkedWorkflow = WorkflowDocument.MainId;

    /// <summary>The question of demo step 1: it names Employee and Salary.</summary>
    public const string Question = "What is the salary of each employee?";

    /// <summary>The name of the project file of use case 1.</summary>
    public const string DepartmentsProjectFile = "bonus-by-department.flowchemy.json";

    /// <summary>The question use case 1 asks the Conversation about the totals.</summary>
    public const string DepartmentsQuestion = "Which department got the most bonus in total, and how much was it?";

    /// <summary>The name of the project file of use case 1, whole (Iteration 10): one Hub, exact numbers.</summary>
    public const string ExactProjectFile = "bonus-exact.flowchemy.json";

    /// <summary>What to ask the Conversation of <see cref="ExactProjectFile"/>.</summary>
    public const string ExactQuestion = "Total bonus by department for 2026";

    /// <summary>How many people the demo has unless it is told otherwise: those of <see cref="HrSample"/>.</summary>
    public const int SamplePeople = 12;

    /// <summary>How many people Iteration 10's demo step 5 has.</summary>
    public const int ManyPeople = 5_000;

    /// <summary>The most people the demo is made with: every bonus still fits in one table.</summary>
    public const int MostPeople = 7_000;

    /// <summary>The ontology, as LinkML YAML: four confirmed things, a salary's amount Confidential.</summary>
    public const string Ontology = $$"""
        id: https://neurail.local/onto/hr_bonus
        name: {{OntologyName}}
        description: The people, departments, pay and bonuses of the bonus demo.
        imports: [linkml:types]
        default_range: string
        classes:
          Employee:
            description: One person we employ.
            aliases: [staff, person]
            slots: [emp_id, first_name, last_name, works_in]
            annotations: { neurail.source: {{DatabaseCredential}}, neurail.table: Employees, neurail.status: confirmed }
          Department:
            description: A team that people work in.
            aliases: [team]
            slots: [dept_id, dept_name, location]
            annotations: { neurail.source: {{DatabaseCredential}}, neurail.table: Departments, neurail.status: confirmed }
          Salary:
            description: What one employee earns in a year.
            aliases: [pay]
            slots: [salary_id, paid_to, amount, since]
            annotations: { neurail.source: {{DatabaseCredential}}, neurail.table: Salaries, neurail.status: confirmed }
          Bonus:
            description: The bonus one employee got for one year.
            slots: [bonus_for, bonus_year, bonus_amount]
            annotations: { neurail.source: "$store:{{StoreName}}", neurail.table: "{{WorkbookFile}}#{{BonusSheet}}", neurail.status: confirmed }
        slots:
          emp_id:       { range: integer, identifier: true, annotations: { neurail.column: EmpID } }
          first_name:   { annotations: { neurail.column: FirstName } }
          last_name:    { annotations: { neurail.column: LastName } }
          works_in:     { range: Department, title: works in, annotations: { neurail.column: DeptID, neurail.status: confirmed } }
          dept_id:      { range: integer, identifier: true, annotations: { neurail.column: DeptID } }
          dept_name:    { annotations: { neurail.column: Name } }
          location:     { annotations: { neurail.column: Location } }
          salary_id:    { range: integer, identifier: true, annotations: { neurail.column: SalaryID } }
          paid_to:      { range: Employee, title: is paid to, annotations: { neurail.column: EmpID, neurail.status: confirmed } }
          amount:       { range: decimal, annotations: { neurail.column: Salary, neurail.sensitivity: confidential } }
          since:        { range: date, annotations: { neurail.column: Since } }
          bonus_for:    { range: Employee, title: is for, annotations: { neurail.column: EmpID, neurail.status: confirmed } }
          bonus_year:   { range: integer, annotations: { neurail.column: Year } }
          bonus_amount: { range: decimal, annotations: { neurail.column: Bonus } }
        """;

    private static readonly (int Id, string Name, string Location)[] AllDepartments =
    [
        (10, "Management", "Zurich"), (20, "Engineering", "Berlin"), (30, "Analytics", "Lisbon"),
        (40, "Sales", "Madrid"), (50, "Support", "Dublin"), (60, "Finance", "Vienna"), (70, "Marketing", "Paris"), (80, "Operations", "Oslo"),
    ];

    private static readonly string[] FirstNames = ["Ada", "Ben", "Chloe", "Dev", "Emma", "Farid", "Grace", "Hana", "Ivan", "Jade", "Kofi", "Lena", "Milo", "Nora", "Omar", "Pia", "Quinn", "Rosa", "Sam", "Tara"];

    private static readonly string[] LastNames = ["Adler", "Bauer", "Costa", "Dahl", "Evans", "Fischer", "Garcia", "Holm", "Ito", "Jensen", "Klein", "Lopez", "Meyer", "Nagy", "Olsen", "Perez", "Quist", "Roth", "Suzuki", "Toth", "Unger", "Vega", "Weber"];

    private sealed record Person(int Id, string FirstName, string LastName, int Department, decimal Salary);

    // The twelve people of the sample in three departments; or made-up people, always the same, spread over eight.
    private static List<Person> People(int count)
    {
        if (count is < 1 or > MostPeople)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, $"The demo has 1 to {MostPeople} people.");
        }

        return count == SamplePeople
            ? [.. HrSample.Rows().Select(each => new Person(each.EmpID, each.FirstName, each.LastName, DepartmentOf(each), each.Salary))]
            : [.. Enumerable.Range(0, count).Select(i => new Person(
                1001 + i,
                FirstNames[i % FirstNames.Length],
                LastNames[((i / FirstNames.Length) + (i * 7)) % LastNames.Length],
                AllDepartments[((i * 5) + (i / 11)) % AllDepartments.Length].Id,
                42_000m + (i * 7_919m % 400 * 150)))];
    }

    private static IEnumerable<(int Id, string Name, string Location)> Departments(int count) => count == SamplePeople ? AllDepartments.Take(3) : AllDepartments;

    /// <summary>The statements that make <see cref="DatabaseFile"/>: the people, their departments and one salary each.</summary>
    /// <param name="people">How many people: the twelve of <see cref="HrSample"/> in three departments, or made-up people in eight.</param>
    /// <returns>The SQL, for SQLite, in one transaction.</returns>
    public static string CreateSql(int people = SamplePeople)
    {
        var all = People(people);
        var lines = new List<string>
        {
            "BEGIN;",
            "CREATE TABLE Departments (DeptID INTEGER PRIMARY KEY, Name TEXT NOT NULL, Location TEXT);",
            "CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, FirstName TEXT NOT NULL, LastName TEXT NOT NULL, DeptID INTEGER REFERENCES Departments(DeptID));",
            "CREATE TABLE Salaries (SalaryID INTEGER PRIMARY KEY, EmpID INTEGER REFERENCES Employees(EmpID), Salary NUMERIC, Since DATE);",
        };
        lines.AddRange(Departments(people).Select(each => $"INSERT INTO Departments VALUES ({each.Id}, '{each.Name}', '{each.Location}');"));
        // The names hold no quotes.
        lines.AddRange(all.Select(each => string.Create(CultureInfo.InvariantCulture, $"INSERT INTO Employees VALUES ({each.Id}, '{each.FirstName}', '{each.LastName}', {each.Department});")));
        lines.AddRange(all.Select((each, i) => string.Create(CultureInfo.InvariantCulture, $"INSERT INTO Salaries VALUES ({i + 1}, {each.Id}, {each.Salary}, '2026-01-01');")));
        lines.Add("COMMIT;");
        return string.Join('\n', lines);
    }

    /// <summary>
    /// The sheet of <see cref="WorkbookFile"/>: a bonus per person for 2026, and for 2025 too (for the twelve: everyone;
    /// for made-up people: two in five), a part of a month's pay that depends on the department.
    /// </summary>
    /// <param name="people">How many people, as for <see cref="CreateSql"/>.</param>
    /// <returns>The table, named after the sheet.</returns>
    public static Table Bonuses(int people = SamplePeople) => new(
        BonusSheet,
        [new TableColumn("EmpID", ColumnType.Number), new TableColumn("Year", ColumnType.Number), new TableColumn("Bonus", ColumnType.Number)],
        [.. BonusRows(people).Select(each => new object?[] { (decimal)each.Person.Id, (decimal)each.Year, each.Bonus })]);

    /// <summary>The total bonus of each department, which the demo's projects must come to: NeuRail's sums, checked against these.</summary>
    /// <param name="people">How many people, as for <see cref="CreateSql"/>.</param>
    /// <param name="year">The year; <see langword="null"/> for both.</param>
    /// <returns>The departments that have a bonus, by name, with their totals.</returns>
    public static IReadOnlyDictionary<string, decimal> Totals(int people = SamplePeople, int? year = null) =>
        BonusRows(people).Where(each => year is null || each.Year == year)
            .GroupBy(each => AllDepartments.First(department => department.Id == each.Person.Department).Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(each => each.Bonus), StringComparer.Ordinal);

    private static IEnumerable<(Person Person, int Year, decimal Bonus)> BonusRows(int people)
    {
        var all = People(people);
        for (var i = 0; i < all.Count; i++)
        {
            var each = all[i];
            var share = people == SamplePeople ? (4 - (each.Department / 10m)) / 3 : (1 + (each.Department / 10 % 3)) / 2m;
            if (people == SamplePeople || i % 5 < 2)
            {
                yield return (each, 2025, Math.Round(each.Salary / 12 * 0.5m * share, 0));
            }

            yield return (each, 2026, Math.Round(each.Salary / 12 * share, 0));
        }
    }

    /// <summary>The name of the agent of the projects.</summary>
    public const string AgentName = "Analyst";

    /// <summary>The agent of the projects (DEC-172): the assistant <see cref="ModelAssistant"/> with the model <see cref="Model"/>.</summary>
    /// <returns>The agent.</returns>
    public static AgentDefinition Agent() => new() { Name = AgentName, Assistant = ModelAssistant, Model = Model, Temperature = 0.7 };

    /// <summary>The project: its main workflow is demo step 1.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument Project() => new()
    {
        Name = "Bonus demo",
        Description = $"Employees, departments and salaries in a database, bonuses in Excel. The Hub's agent \"{AgentName}\" uses the assistant \"{ModelAssistant}\" and reads only the tables linked to the Hub.",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = [Agent()] },
        Workflows = [Linked()],
    };

    /// <summary>The project of use case 1 (Iteration 9, first pass): the total bonus by department, as a chart, a workbook and an answer.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument DepartmentsProject() => new()
    {
        Name = "Bonus by department",
        Description = $"The total bonus by department: people and departments from a database, bonuses from Excel, the sums by Calculate. The Hub's agent \"{AgentName}\" uses the assistant \"{ModelAssistant}\".",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = [Agent()] },
        Workflows = [ByDepartment()],
    };

    /// <summary>
    /// The project of use case 1, whole (Iteration 10, demo step 5): one Hub with the agent, for a Conversation that gets
    /// exact totals, and the same Hub without an agent, whose joined rows Calculate adds up for a chart and a workbook.
    /// </summary>
    /// <returns>The project.</returns>
    public static ProjectDocument ExactProject() => new()
    {
        Name = "Bonus, exact",
        Description = $"The total bonus by department from one Hub: NeuRail joins the tables and adds up; the agent \"{AgentName}\" only asks for the totals. The chart and the workbook use no model.",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = [Agent()] },
        Workflows = [Exact()],
    };

    /// <summary>The text files of the demo, by their path inside the folder; the script writes the database and the workbook.</summary>
    /// <param name="people">How many people the database and the workbook have, as for <see cref="CreateSql"/>: the README says their totals.</param>
    /// <returns>The files' texts.</returns>
    public static IReadOnlyDictionary<string, string> Files(int people = SamplePeople) => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ProjectFile] = ProjectSerializer.Write(Project()),
        [DepartmentsProjectFile] = ProjectSerializer.Write(DepartmentsProject()),
        [ExactProjectFile] = ProjectSerializer.Write(ExactProject()),
        [OntologyFile] = Ontology + "\n",
        ["README.md"] = Readme(people),
    };

    private static string Said(IReadOnlyDictionary<string, decimal> totals) =>
        string.Join(", ", totals.OrderByDescending(total => total.Value).Select(total => string.Create(CultureInfo.InvariantCulture, $"{total.Key} {total.Value:N0}")));

    private static string Readme(int people) => $"""
        # Bonus demo

        The files of the bonus demo, for {people:N0} people. No file holds a key or a password.

        - `{DatabaseFile}`: a SQLite database with Employees, Departments and Salaries.
        - `{WorkbookFile}`: the bonuses of 2025 and 2026, on the sheet {BonusSheet}.
        - `{OntologyFile}`: what the tables mean. A salary's amount is Confidential.
        - `{ProjectFile}`: the project of step 1, to import.
        - `{DepartmentsProjectFile}`: the project of "Total bonus by department", to import.
        - `{ExactProjectFile}`: the project of "Exact numbers from one Hub", to import.

        For the 5,000 people of Iteration 10's last demo step: `dotnet run scripts/make-bonus-demo.cs <folder> {ManyPeople}`.

        ## Once, in NeuRail
        1. Stores: add a store named **{StoreName}** that points at this folder, and offer `.db` and `.xlsx` in it.
        2. Credentials: under Database connections, add a SQLite connection named **{DatabaseCredential}** with the store `$store:{StoreName}` and the file `{DatabaseFile}`.
        3. Assistants: add an assistant named **{ModelAssistant}**, for example a local Ollama, and list its models. The projects' agent **{AgentName}** names the model `{Model}`: to use another, open the agent from the Agent card. For exact numbers the model must be able to call tools.
        4. Ontologies: import `{OntologyFile}`. It is named **{OntologyName}**.
        5. Projects: import `{ProjectFile}`, `{DepartmentsProjectFile}` and `{ExactProjectFile}`.

        ## Step 1: only what is linked
        Open the project **Bonus demo**, open the run panel and choose **Developer** above the terminal, then **Run**.
        Only Employees is linked to the Hub, so the answer ends with "Salary: its table Salaries in {DatabaseCredential}
        isn't linked", and the terminal shows one read, of Employee, and no read of Salaries.

        Now add a **Data Table**: Database `{DatabaseCredential}`, Table `Salaries`, and under its advanced settings Ontology
        `$onto:{OntologyName}`. Drag from its **Source** output to the Hub's **Tables** input and run again: the agent reads
        both tables, and the amounts reach the model as ••••, because they are Confidential.

        ## Total bonus by department
        Open the project **Bonus by department** and choose **Run**. Calculate matches Employees with Departments and with
        the bonuses of the workbook, and adds them up over both years: {Said(Totals(people))}.
        The result is a bar chart, the workbook `bonus-by-department.xlsx`, and the Conversation's answer to
        "{DepartmentsQuestion}". The sums are Calculate's: the agent reads them in the Hub's Brief and doesn't add anything up itself.

        ## Exact numbers from one Hub
        Open the project **Bonus, exact**. Employees, Departments and Bonus are linked to two Hubs.

        1. **Run.** The Hub without an agent joins the three tables along the ontology, one row per bonus, and gives the
           rows to Calculate, which keeps those of 2026 and adds them up by department. The chart and the workbook
           `bonus-2026-by-department.xlsx` say: {Said(Totals(people, 2026))}.
           The terminal (Developer) shows the three reads and no model call.
        2. **Chat.** Open the Conversation's Chat tab and ask "{ExactQuestion}". The agent sees at most 200 rows of each
           table, so it asks NeuRail for the totals; NeuRail adds up every row and the answer has the same numbers as
           the chart. The answer says under it that only part of the rows were shown to the agent, and that the totals
           are of every row.

        """.ReplaceLineEndings(Environment.NewLine);

    private static int DepartmentOf(HrEmployee each) => each.Designation switch
    {
        "Engineer" => 20,
        "Analyst" => 30,
        _ => 10,
    };

    private static WorkflowDocument Linked() => new()
    {
        Id = LinkedWorkflow,
        Name = "Only what is linked",
        // The cards are tall, so they stand apart. Salaries is not on the canvas: step 1 adds and links it by hand, and
        // until then nothing of the workflow reads that table.
        Widgets =
        [
            Node("employees", "flowchemy.data-table", "Employees", 60, 40, OnTheDatabase("Employees")),
            AgentCard("analyst", 60, 600),
            Hub("hub", null, 480, 40),
            Variables("question", 480, 600, "Question", Question),
            Conversation("chat", 900, 40) with { Result = new ResultSettings { Name = "The answer" } },
        ],
        Links =
        [
            new Link("employees.source", "hub.tables"),
            new Link("analyst.out", "hub.agent"),
            new Link("hub.hub", "chat.hub"),
            new Link("question.question", "chat.question"),
        ],
    };

    private static WorkflowDocument ByDepartment() => new()
    {
        Id = WorkflowDocument.MainId,
        Name = "Total bonus by department",
        Widgets =
        [
            Node("employees", "flowchemy.data-table", "Employees", 60, 40, OnTheDatabase("Employees")),
            Node("departments", "flowchemy.data-table", "Departments", 60, 560, OnTheDatabase("Departments")),
            Node("bonus", "flowchemy.data-table", "Bonus", 60, 1080, OnTheWorkbook()),
            Node("totals", "flowchemy.calculate", "Total by department", 480, 40, new JsonObject
            {
                ["matches"] = "Employees.DeptID = Departments.DeptID\nEmployees.EmpID = Bonus.EmpID",
                ["groupBy"] = "Departments.Name",
                ["formulas"] = new JsonObject { ["TotalBonus"] = "sum(Bonus.Bonus)" },
                ["name"] = "Totals",
            }),
            Node("chart", "flowchemy.chart", "Chart", 900, 40, new JsonObject { ["kind"] = "bar", ["title"] = "Total bonus by department" }),
            Node("workbook", "flowchemy.spreadsheet-writer", "Workbook", 900, 560, new JsonObject { ["fileName"] = "bonus-by-department" }) with { Version = 2 },
            AgentCard("analyst", 480, 1080),
            Variables("question", 480, 1500, "Question", DepartmentsQuestion),
            Hub("hub", null, 900, 1080),
            Conversation("chat", 1320, 1080),
        ],
        Links =
        [
            new Link("employees.table", "totals.tables"),
            new Link("departments.table", "totals.tables"),
            new Link("bonus.table", "totals.tables"),
            new Link("totals.result", "chart.table"),
            new Link("totals.result", "workbook.tables"),
            new Link("departments.source", "hub.tables"),
            new Link("totals.result", "hub.brief"),
            new Link("analyst.out", "hub.agent"),
            new Link("hub.hub", "chat.hub"),
            new Link("question.question", "chat.question"),
        ],
    };

    private static WorkflowDocument Exact() => new()
    {
        Id = WorkflowDocument.MainId,
        Name = "Exact numbers from one Hub",
        // Salaries stays off the canvas: nothing here needs a Confidential amount.
        Widgets =
        [
            Node("employees", "flowchemy.data-table", "Employees", 60, 40, OnTheDatabase("Employees")),
            Node("departments", "flowchemy.data-table", "Departments", 60, 560, OnTheDatabase("Departments")),
            Node("bonus", "flowchemy.data-table", "Bonus", 60, 1080, OnTheWorkbook()),
            Hub("rows", "The rows, no agent", 480, 40),
            Node("totals", "flowchemy.calculate", "2026 by department", 900, 40, new JsonObject
            {
                ["where"] = "bonus_year = 2026",
                ["groupBy"] = "bonus_for_works_in_dept_name",
                ["formulas"] = new JsonObject { ["TotalBonus"] = "sum(bonus_amount)" },
                ["name"] = "Totals",
            }),
            Node("chart", "flowchemy.chart", "Chart", 1320, 40, new JsonObject { ["kind"] = "bar", ["title"] = "Bonus 2026 by department" }),
            Node("workbook", "flowchemy.spreadsheet-writer", "Workbook", 1320, 560, new JsonObject { ["fileName"] = "bonus-2026-by-department" }) with { Version = 2 },
            AgentCard("analyst", 480, 1500),
            Hub("hub", "The agent's Hub", 480, 1080),
            Conversation("chat", 900, 1080),
        ],
        Links =
        [
            new Link("employees.source", "rows.tables"),
            new Link("departments.source", "rows.tables"),
            new Link("bonus.source", "rows.tables"),
            new Link("rows.table", "totals.tables"),
            new Link("totals.result", "chart.table"),
            new Link("totals.result", "workbook.tables"),
            new Link("employees.source", "hub.tables"),
            new Link("departments.source", "hub.tables"),
            new Link("bonus.source", "hub.tables"),
            new Link("analyst.out", "hub.agent"),
            new Link("hub.hub", "chat.hub"),
        ],
    };

    private static JsonObject OnTheDatabase(string table) =>
        new() { ["connection"] = DatabaseCredential, ["tableName"] = table, ["ontology"] = $"$onto:{OntologyName}" };

    private static JsonObject OnTheWorkbook() => new()
    {
        ["store"] = $"$store:{StoreName}",
        ["path"] = WorkbookFile,
        ["sheet"] = BonusSheet,
        ["ontology"] = $"$onto:{OntologyName}",
    };

    private static WidgetNode AgentCard(string id, double x, double y) =>
        Node(id, "flowchemy.agent", null, x, y, new JsonObject { ["agent"] = AgentName }) with { Version = 2 };

    private static WidgetNode Hub(string id, string? label, double x, double y) => Node(id, "flowchemy.hub", label, x, y, []);

    private static WidgetNode Conversation(string id, double x, double y) => Node(id, "flowchemy.chat", null, x, y, []) with { Version = 3 };

    private static WidgetNode Variables(string id, double x, double y, string name, string value) =>
        Node(id, "flowchemy.start", null, x, y, new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = name, ["value"] = value }) }) with { Version = 2 };

    private static WidgetNode Node(string id, string type, string? label, double x, double y, JsonObject properties) =>
        new() { Id = id, Type = type, Version = 1, Label = label, Position = new Position(x, y), Properties = properties };
}
