using System.Globalization;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.TestKit.Ontology;

namespace NeuRail.TestKit;

/// <summary>
/// The files of the bonus demo (Iteration 9's demo script): a database with Employees, Departments and Salaries, a workbook
/// with the bonuses, the ontology that says what they mean (a salary's amount is Confidential) and a project whose first
/// workflow asks Chat about salaries with only Employees linked (Salaries is added and linked by hand in step 1). <c>scripts/make-bonus-demo.cs</c> writes them into a
/// folder. No file holds a key: the workflow names an assistant the owner creates.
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

    /// <summary>The question use case 1 asks Chat about the totals.</summary>
    public const string DepartmentsQuestion = "Which department got the most bonus in total, and how much was it?";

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

    private static readonly (int Id, string Name, string Location)[] Departments = [(10, "Management", "Zurich"), (20, "Engineering", "Berlin"), (30, "Analytics", "Lisbon")];

    /// <summary>The statements that make <see cref="DatabaseFile"/>: the twelve people of <see cref="HrSample"/>, three departments and one salary each.</summary>
    /// <returns>The SQL, for SQLite.</returns>
    public static string CreateSql()
    {
        var lines = new List<string>
        {
            "CREATE TABLE Departments (DeptID INTEGER PRIMARY KEY, Name TEXT NOT NULL, Location TEXT);",
            "CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, FirstName TEXT NOT NULL, LastName TEXT NOT NULL, DeptID INTEGER REFERENCES Departments(DeptID));",
            "CREATE TABLE Salaries (SalaryID INTEGER PRIMARY KEY, EmpID INTEGER REFERENCES Employees(EmpID), Salary NUMERIC, Since DATE);",
        };
        lines.AddRange(Departments.Select(each => $"INSERT INTO Departments VALUES ({each.Id}, '{each.Name}', '{each.Location}');"));
        // The sample's names hold no quotes.
        lines.AddRange(HrSample.Rows().Select(each => $"INSERT INTO Employees VALUES ({each.EmpID}, '{each.FirstName}', '{each.LastName}', {DepartmentOf(each)});"));
        lines.AddRange(HrSample.Rows().Select((each, i) => string.Create(CultureInfo.InvariantCulture, $"INSERT INTO Salaries VALUES ({i + 1}, {each.EmpID}, {each.Salary}, '2026-01-01');")));
        return string.Join('\n', lines);
    }

    /// <summary>The sheet of <see cref="WorkbookFile"/>: one bonus per person for 2025 and 2026, a twentieth and a tenth of a month's pay times their department's number.</summary>
    /// <returns>The table, named after the sheet.</returns>
    public static Table Bonuses() => new(
        BonusSheet,
        [new TableColumn("EmpID", ColumnType.Number), new TableColumn("Year", ColumnType.Number), new TableColumn("Bonus", ColumnType.Number)],
        [
            .. HrSample.Rows().SelectMany(each => new[] { 2025, 2026 }.Select(year =>
                new object?[] { (decimal)each.EmpID, (decimal)year, Math.Round(each.Salary / 12 * (year == 2025 ? 0.5m : 1m) * (4 - (DepartmentOf(each) / 10m)) / 3, 0) })),
        ]);

    /// <summary>The name of the agent Chat names in both projects.</summary>
    public const string AgentName = "Analyst";

    /// <summary>The agent of both projects (DEC-172): the assistant <see cref="ModelAssistant"/> with the model <see cref="Model"/>.</summary>
    /// <returns>The agent.</returns>
    public static AgentDefinition Agent() => new() { Name = AgentName, Assistant = ModelAssistant, Model = Model, Temperature = 0.7 };

    /// <summary>The project: its main workflow is demo step 1.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument Project() => new()
    {
        Name = "Bonus demo",
        Description = $"Employees, departments and salaries in a database, bonuses in Excel. Chat's agent \"{AgentName}\" uses the assistant \"{ModelAssistant}\" and reads only the tables linked to it.",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = [Agent()] },
        Workflows = [Linked()],
    };

    /// <summary>The project of use case 1 (Iteration 9, first pass): the total bonus by department, as a chart, a workbook and an answer.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument DepartmentsProject() => new()
    {
        Name = "Bonus by department",
        Description = $"The total bonus by department: people and departments from a database, bonuses from Excel, the sums by Calculate. Chat uses the assistant \"{ModelAssistant}\".",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = [Agent()] },
        Workflows = [ByDepartment()],
    };

    /// <summary>The text files of the demo, by their path inside the folder; the script writes the database and the workbook.</summary>
    /// <returns>The files' texts.</returns>
    public static IReadOnlyDictionary<string, string> Files() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ProjectFile] = ProjectSerializer.Write(Project()),
        [DepartmentsProjectFile] = ProjectSerializer.Write(DepartmentsProject()),
        [OntologyFile] = Ontology + "\n",
        ["README.md"] = Readme,
    };

    private static string Readme => $"""
        # Bonus demo

        The files of Iteration 9's demo script. No file holds a key or a password.

        - `{DatabaseFile}`: a SQLite database with Employees, Departments and Salaries.
        - `{WorkbookFile}`: the bonuses of 2025 and 2026, on the sheet {BonusSheet}.
        - `{OntologyFile}`: what the tables mean. A salary's amount is Confidential.
        - `{ProjectFile}`: the project of step 1, to import.
        - `{DepartmentsProjectFile}`: the project of "Total bonus by department", to import.

        ## Once, in NeuRail
        1. Stores: add a store named **{StoreName}** that points at this folder, and offer `.db` and `.xlsx` in it.
        2. Credentials: under Database connections, add a SQLite connection named **{DatabaseCredential}** with the store `$store:{StoreName}` and the file `{DatabaseFile}`.
        3. Assistants: add an assistant named **{ModelAssistant}**, for example a local Ollama, and list its models. The projects' agent **{AgentName}** names the model `{Model}`: to use another, open the agent from Chat's Agent field.
        4. Ontologies: import `{OntologyFile}`. It is named **{OntologyName}**.
        5. Projects: import `{ProjectFile}` and `{DepartmentsProjectFile}`.

        ## Step 1: only what is linked
        Open the project **Bonus demo**, open the run panel and choose **Developer** above the terminal, then **Run**.
        Only Employees is linked to Chat, so the answer ends with "Salary: its table Salaries in {DatabaseCredential}
        isn't linked", and the terminal shows one read, of Employee, and no read of Salaries.

        Now add a **Data Table**: Database `{DatabaseCredential}`, Table `Salaries`, and under its advanced settings Ontology
        `$onto:{OntologyName}`. Drag from its **Source** output to Chat's **Tables** input and run again: Chat reads both
        tables, and the amounts reach the model as ••••, because they are Confidential.

        ## Total bonus by department
        Open the project **Bonus by department** and choose **Run**. Calculate matches Employees with Departments and with
        the bonuses of the workbook, and adds them up: Management 42,438, Engineering 30,628 and Analytics 10,306 over both
        years. The result is a bar chart, the workbook `bonus-by-department.xlsx`, and Chat's answer to "{DepartmentsQuestion}".
        The sums are Calculate's: Chat reads them in its Brief and doesn't add anything up itself.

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
            Variables("question", 480, 40, "Question", Question),
            Node("chat", "flowchemy.chat", "Chat", 480, 360, new JsonObject { ["agent"] = AgentName }) with { Version = 2, Result = new ResultSettings { Name = "Chat's answer" } },
        ],
        Links = [new Link("employees.source", "chat.tables"), new Link("question.question", "chat.question")],
    };

    private static WorkflowDocument ByDepartment() => new()
    {
        Id = WorkflowDocument.MainId,
        Name = "Total bonus by department",
        Widgets =
        [
            Node("employees", "flowchemy.data-table", "Employees", 60, 40, OnTheDatabase("Employees")),
            Node("departments", "flowchemy.data-table", "Departments", 60, 560, OnTheDatabase("Departments")),
            Node("bonus", "flowchemy.data-table", "Bonus", 60, 1080, new JsonObject
            {
                ["store"] = $"$store:{StoreName}",
                ["path"] = WorkbookFile,
                ["sheet"] = BonusSheet,
                ["ontology"] = $"$onto:{OntologyName}",
            }),
            Node("totals", "flowchemy.calculate", "Total by department", 480, 40, new JsonObject
            {
                ["matches"] = "Employees.DeptID = Departments.DeptID\nEmployees.EmpID = Bonus.EmpID",
                ["groupBy"] = "Departments.Name",
                ["formulas"] = new JsonObject { ["TotalBonus"] = "sum(Bonus.Bonus)" },
                ["name"] = "Totals",
            }),
            Variables("question", 480, 700, "Question", DepartmentsQuestion),
            Node("chart", "flowchemy.chart", "Chart", 900, 40, new JsonObject { ["kind"] = "bar", ["title"] = "Total bonus by department" }),
            Node("workbook", "flowchemy.spreadsheet-writer", "Workbook", 900, 560, new JsonObject { ["fileName"] = "bonus-by-department" }) with { Version = 2 },
            Node("chat", "flowchemy.chat", "Chat", 900, 1080, new JsonObject { ["agent"] = AgentName }) with { Version = 2 },
        ],
        Links =
        [
            new Link("employees.table", "totals.tables"),
            new Link("departments.table", "totals.tables"),
            new Link("bonus.table", "totals.tables"),
            new Link("totals.result", "chart.table"),
            new Link("totals.result", "workbook.tables"),
            new Link("departments.source", "chat.tables"),
            new Link("totals.result", "chat.brief"),
            new Link("question.question", "chat.question"),
        ],
    };

    private static JsonObject OnTheDatabase(string table) =>
        new() { ["connection"] = DatabaseCredential, ["tableName"] = table, ["ontology"] = $"$onto:{OntologyName}" };

    private static WidgetNode Variables(string id, double x, double y, string name, string value) =>
        Node(id, "flowchemy.start", null, x, y, new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = name, ["value"] = value }) }) with { Version = 2 };

    private static WidgetNode Node(string id, string type, string? label, double x, double y, JsonObject properties) =>
        new() { Id = id, Type = type, Version = 1, Label = label, Position = new Position(x, y), Properties = properties };
}
