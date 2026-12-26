using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;

namespace NeuRail.TestKit;

/// <summary>
/// The files of the Claude demo (Iteration 7's demo steps 1 to 3, prepared in Iteration 8): one project with three
/// workflows that name a Claude assistant, and the two tools its agents use. <c>scripts/make-claude-demo.cs</c> writes
/// them into a folder; <c>docs/help/claude-demo.md</c> is the walkthrough. No file holds a key: the key lives only in
/// the assistant and the credential the owner creates.
/// </summary>
public static class ClaudeDemo
{
    /// <summary>The name of the assistant every workflow of the demo uses.</summary>
    public const string AssistantName = "Claude demo";

    /// <summary>The name of the vault credential the assistant uses: the one place the key goes.</summary>
    public const string KeyName = "Claude_demo";

    /// <summary>What the walkthrough shows where the key goes. It is no key and can't be mistaken for one.</summary>
    public const string KeyPlaceholder = "PASTE-YOUR-CLAUDE-KEY-HERE";

    /// <summary>The model the demo's widgets name. Change it on a widget to try another.</summary>
    public const string Model = "claude-sonnet-5-6";

    /// <summary>The name of the project file.</summary>
    public const string ProjectFile = "claude-demo.flowchemy.json";

    /// <summary>The file the tool <c>add_note</c> writes to, in the demo folder.</summary>
    public const string NotesFile = "notes.txt";

    /// <summary>The id of the workflow with Claude in a Hub.</summary>
    public const string ChatWorkflow = "chat";

    /// <summary>The id of the workflow with one Agent and two tools.</summary>
    public const string AgentWorkflow = "agent";

    /// <summary>The id of the workflow with a Lead Agent and two helpers.</summary>
    public const string LeadWorkflow = "lead";

    /// <summary>One tool of the demo, as the Tools page takes it.</summary>
    /// <param name="Name">The tool's name.</param>
    /// <param name="Description">What the model reads about it.</param>
    /// <param name="OnlyReads">Whether the administrator marks it "only reads".</param>
    /// <param name="Inputs">Its inputs, each with the description the model reads.</param>
    /// <param name="Script">Its PowerShell script.</param>
    public sealed record Tool(string Name, string Description, bool OnlyReads, IReadOnlyList<(string Name, string Description)> Inputs, string Script)
    {
        /// <summary>The name of the tool's one output.</summary>
        public const string Output = "result";

        /// <summary>The script's file in the demo folder.</summary>
        public string File => $"tools/{Name}.ps1";
    }

    /// <summary>The agent of the first workflow's Hub and of the lead: it only names the assistant and the model.</summary>
    public const string PlainAgent = "Claude";

    /// <summary>The agent of the second workflow, with both tools.</summary>
    public const string OrderAgent = "Order agent";

    /// <summary>The lead's helper that looks orders up.</summary>
    public const string ClerkAgent = "Order clerk";

    /// <summary>The lead's helper that adds notes.</summary>
    public const string WriterAgent = "Note writer";

    /// <summary>The project: three workflows whose agents talk through the assistant <see cref="AssistantName"/>.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument Project() => new()
    {
        Name = "Claude demo",
        Description = $"Claude in a Hub, an agent with two tools in a Hub, and a Lead Agent with two helpers. The project's four agents use the assistant \"{AssistantName}\", whose key is the credential \"{KeyName}\": put your key there. Walkthrough: docs/help/claude-demo.md.",
        Category = "Demos",
        Configuration = new ProjectConfiguration { Agents = Agents() },
        Workflows = [Chat(), Agent(), Lead()],
    };

    /// <summary>The project's agents (DEC-172): every one on <see cref="AssistantName"/> and <see cref="Model"/>.</summary>
    /// <returns>The agents.</returns>
    public static IReadOnlyList<AgentDefinition> Agents() =>
    [
        OnClaude(PlainAgent),
        OnClaude(OrderAgent) with { Tools = ["find_order", "add_note"] },
        OnClaude(ClerkAgent) with { Purpose = "Finds an order by its number and says its status and whether it is late.", Tools = ["find_order"] },
        OnClaude(WriterAgent) with { Purpose = "Adds a note to an order. Give it the order's number and what the note should say.", Tools = ["add_note"] },
    ];

    /// <summary>The two tools: <c>find_order</c> only reads, <c>add_note</c> writes a line to a file in the folder.</summary>
    /// <param name="folder">The demo folder, where <see cref="NotesFile"/> is.</param>
    /// <returns>The tools.</returns>
    public static IReadOnlyList<Tool> Tools(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        // PowerShell ends a single-quoted text at ' and at the four curly single quotes; doubling each keeps the path one text.
        var notes = string.Concat(Path.Join(folder, NotesFile).Select(character => character is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B' ? $"{character}{character}" : $"{character}"));
        return
        [
            new Tool(
                "find_order",
                "Looks up one order by its number and says who it is for, what it holds, its status and whether it is late. It changes nothing.",
                OnlyReads: true,
                [("number", "The order's number, digits only, for example 1042.")],
                """
                # Claude demo: looks up an order. The inputs arrive as JSON on standard input.
                $in = [Console]::In.ReadToEnd() | ConvertFrom-Json
                $orders = @{
                    '1042' = 'Order 1042 for Mara Lindqvist: 3 oak shelves. Paid. Shipped on 2026-12-18, due on 2026-12-22. LATE: the carrier reports a delay, new date 2026-12-29.'
                    '1043' = 'Order 1043 for Tobias Renner: 1 standing desk. Paid. Delivered on 2026-12-20, on time.'
                    '1044' = 'Order 1044 for Ines Aguilar: 2 desk lamps. Not paid yet. Not shipped.'
                }
                $number = "$($in.number)" -replace '[^0-9]', ''
                if ($orders.ContainsKey($number)) { $orders[$number] } else { "There is no order $number. The orders are 1042, 1043 and 1044." }
                """),
            new Tool(
                "add_note",
                "Adds a note to an order, for the people who handle it. It writes the note down, so it changes something.",
                OnlyReads: false,
                [("number", "The order's number, digits only, for example 1042."), ("note", "The note, one or two sentences.")],
                $$"""
                # Claude demo: writes a note to notes.txt in the demo folder. The inputs arrive as JSON on standard input.
                $in = [Console]::In.ReadToEnd() | ConvertFrom-Json
                $number = "$($in.number)" -replace '[^0-9]', ''
                $note = "$($in.note)" -replace '\s+', ' '
                Add-Content -LiteralPath '{{notes}}' -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm') | order $number | $note" -Encoding utf8
                "The note is added to order $number."
                """),
        ];
    }

    /// <summary>Every file of the demo, by its path inside the folder.</summary>
    /// <param name="folder">The demo folder.</param>
    /// <returns>The files' texts.</returns>
    public static IReadOnlyDictionary<string, string> Files(string folder)
    {
        var tools = Tools(folder);
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ProjectFile] = ProjectSerializer.Write(Project()),
            [NotesFile] = string.Empty,
            ["README.md"] = Readme(tools),
        };
        foreach (var tool in tools)
        {
            files[tool.File] = tool.Script + Environment.NewLine;
        }

        return files;
    }

    private static string Readme(IReadOnlyList<Tool> tools)
    {
        var lines = new List<string>
        {
            "# Claude demo",
            string.Empty,
            "Follow the walkthrough in the repository: `docs/help/claude-demo.md`.",
            string.Empty,
            $"- `{ProjectFile}`: the project to import. Its four agents use the assistant **{AssistantName}**, which uses the credential **{KeyName}**.",
            $"- The key goes into that credential only, in NeuRail under Credentials, where the walkthrough shows `{KeyPlaceholder}`. No file here holds a key, and none should.",
            $"- `{NotesFile}`: where the tool `add_note` writes.",
            string.Empty,
            "## The two tools, as the Tools page takes them",
        };
        foreach (var tool in tools)
        {
            lines.Add(string.Empty);
            lines.Add($"### {tool.Name}");
            lines.Add($"- Name: `{tool.Name}`");
            lines.Add($"- Description: {tool.Description}");
            lines.Add("- Language: PowerShell 7");
            lines.Add($"- Script: the text of `{tool.File}`");
            lines.Add("- Inputs, one per line:");
            lines.Add(string.Empty);
            lines.AddRange(tool.Inputs.Select(input => $"      {input.Name}: {input.Description}"));
            lines.Add(string.Empty);
            lines.Add($"- Outputs: `{Tool.Output}`");
            lines.Add("- Allow the network: off");
            lines.Add($"- Only reads: {(tool.OnlyReads ? "on" : "off")}");
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    private static WorkflowDocument Chat() => new()
    {
        Id = ChatWorkflow,
        Name = "1 Claude in a Hub",
        Widgets =
        [
            Variables("question", 80, 120, "Question", "In two sentences: what is a visual workflow builder good for?"),
            Card("claude-agent", 80, 320, PlainAgent),
            Hub("claude", "Claude", 380, 120, "Claude's answer"),
        ],
        Links = [new Link("question.question", "claude.brief"), new Link("claude-agent.out", "claude.agent")],
    };

    private static WorkflowDocument Agent() => new()
    {
        Id = AgentWorkflow,
        Name = "2 An agent with tools",
        Widgets =
        [
            Variables("question", 80, 120, "Question", "Look up order 1042. If it is late, add a note to it that the customer must be told the new date. Then say what you found and what you did."),
            Card("order-agent", 80, 320, OrderAgent),
            Hub("agent", "Order agent", 380, 120, "The agent's answer"),
        ],
        Links = [new Link("question.question", "agent.brief"), new Link("order-agent.out", "agent.agent")],
    };

    private static WorkflowDocument Lead() => new()
    {
        Id = LeadWorkflow,
        Name = "3 A lead with helpers",
        Widgets =
        [
            Variables("task", 80, 160, "Task", "Find out whether order 1042 is late. If it is, have a note added to it that the customer must be told the new date. Then say who did what."),
            Node("lead", "flowchemy.lead-agent", "Lead", 380, 160, Names(PlainAgent)) with { Version = 2, Result = new ResultSettings { Name = "The lead's answer" } },
            Hub("clerk", "Order clerk", 420, 420, null),
            Hub("writer", "Note writer", 760, 420, null),
            Card("clerk-agent", 420, 820, ClerkAgent),
            Card("writer-agent", 760, 820, WriterAgent),
        ],
        Links =
        [
            new Link("task.task", "lead.task"),
            new Link("lead.toHelpers", "clerk.brief"), new Link("clerk.answer", "lead.fromHelpers"),
            new Link("lead.toHelpers", "writer.brief"), new Link("writer.answer", "lead.fromHelpers"),
            new Link("clerk-agent.out", "clerk.agent"), new Link("writer-agent.out", "writer.agent"),
        ],
        Frames = [new Frame { Id = "team", Owner = "lead", Position = new Position(380, 360), Size = new CanvasSize(720, 384), Widgets = ["clerk", "writer"] }],
    };

    private static AgentDefinition OnClaude(string name) => new() { Name = name, Assistant = AssistantName, Model = Model };

    private static JsonObject Names(string agent) => new() { ["agent"] = agent };

    // An Agent card: it names an agent of the project, and its link gives the agent to a Hub (DEC-173).
    private static WidgetNode Card(string id, double x, double y, string agent) => Node(id, "flowchemy.agent", null, x, y, Names(agent)) with { Version = 2 };

    // A Hub: the agent linked to it answers its Brief. With a result name, its Answer is a result of the run.
    private static WidgetNode Hub(string id, string label, double x, double y, string? result) => Node(id, "flowchemy.hub", label, x, y, []) with
    {
        Result = result is null ? null : new ResultSettings { Outputs = new Dictionary<string, string> { ["answer"] = result } },
    };

    private static WidgetNode Variables(string id, double x, double y, string name, string value) =>
        Node(id, "flowchemy.start", null, x, y, new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = name, ["value"] = value }) }) with { Version = 2 };

    private static WidgetNode Node(string id, string type, string? label, double x, double y, JsonObject properties) =>
        new() { Id = id, Type = type, Version = 1, Label = label, Position = new Position(x, y), Properties = properties };
}
