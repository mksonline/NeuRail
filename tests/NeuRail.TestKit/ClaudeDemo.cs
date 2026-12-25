using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;

namespace NeuRail.TestKit;

/// <summary>
/// The files of the Claude demo (Iteration 7's demo steps 1 to 3, prepared in Iteration 8): one project with three
/// workflows that name a Claude credential, and the two tools its agents use. <c>scripts/make-claude-demo.cs</c> writes
/// them into a folder; <c>docs/help/claude-demo.md</c> is the walkthrough. No file holds a key: the key lives only in
/// the credential the owner creates.
/// </summary>
public static class ClaudeDemo
{
    /// <summary>The name of the credential every workflow of the demo uses: the one place the key goes.</summary>
    public const string CredentialName = "Claude demo";

    /// <summary>What the walkthrough shows where the key goes. It is no key and can't be mistaken for one.</summary>
    public const string KeyPlaceholder = "PASTE-YOUR-CLAUDE-KEY-HERE";

    /// <summary>The model the demo's widgets name. Change it on a widget to try another.</summary>
    public const string Model = "claude-sonnet-5-6";

    /// <summary>The name of the project file.</summary>
    public const string ProjectFile = "claude-demo.flowchemy.json";

    /// <summary>The file the tool <c>add_note</c> writes to, in the demo folder.</summary>
    public const string NotesFile = "notes.txt";

    /// <summary>The id of the workflow with Claude in an LLM Chat.</summary>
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

    /// <summary>The project: three workflows on the credential <see cref="CredentialName"/>.</summary>
    /// <returns>The project.</returns>
    public static ProjectDocument Project() => new()
    {
        Name = "Claude demo",
        Description = $"Claude in an LLM Chat, an Agent with two tools and a Lead Agent with two helpers. Every model widget uses the credential \"{CredentialName}\": put your key there. Walkthrough: docs/help/claude-demo.md.",
        Category = "Demos",
        Workflows = [Chat(), Agent(), Lead()],
    };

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
            $"- `{ProjectFile}`: the project to import. Its three workflows use the credential **{CredentialName}**.",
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
        Name = "1 Claude in LLM Chat",
        Widgets =
        [
            Node("question", "flowchemy.text-input", "Question", 80, 120, new JsonObject { ["value"] = "In two sentences: what is a visual workflow builder good for?" }),
            Node("claude", "flowchemy.llm-chat", "Claude", 380, 120, OnClaude()),
            Node("answer", "flowchemy.text-output", null, 680, 120, new JsonObject { ["title"] = "Claude's answer" }),
        ],
        Links = [new Link("question.text", "claude.prompt"), new Link("claude.response", "answer.text")],
    };

    private static WorkflowDocument Agent() => new()
    {
        Id = AgentWorkflow,
        Name = "2 An agent with tools",
        Widgets =
        [
            Node("question", "flowchemy.text-input", "Question", 80, 120, new JsonObject
            {
                ["value"] = "Look up order 1042. If it is late, add a note to it that the customer must be told the new date. Then say what you found and what you did.",
            }),
            Node("agent", "flowchemy.agent", "Order agent", 380, 120, OnClaude(new JsonObject { ["tools"] = new JsonArray("find_order", "add_note") })),
            Node("answer", "flowchemy.text-output", null, 680, 120, new JsonObject { ["title"] = "The agent's answer" }),
        ],
        Links = [new Link("question.text", "agent.question"), new Link("agent.answer", "answer.text")],
    };

    private static WorkflowDocument Lead() => new()
    {
        Id = LeadWorkflow,
        Name = "3 A lead with helpers",
        Widgets =
        [
            Node("task", "flowchemy.text-input", "Task", 80, 160, new JsonObject
            {
                ["value"] = "Find out whether order 1042 is late. If it is, have a note added to it that the customer must be told the new date. Then say who did what.",
            }),
            Node("lead", "flowchemy.lead-agent", "Lead", 380, 160, OnClaude()),
            Node("clerk", "flowchemy.agent", "Order clerk", 420, 420, OnClaude(new JsonObject
            {
                ["purpose"] = "Finds an order by its number and says its status and whether it is late.",
                ["tools"] = new JsonArray("find_order"),
            })),
            Node("writer", "flowchemy.agent", "Note writer", 760, 420, OnClaude(new JsonObject
            {
                ["purpose"] = "Adds a note to an order. Give it the order's number and what the note should say.",
                ["tools"] = new JsonArray("add_note"),
            })),
            Node("answer", "flowchemy.text-output", null, 1160, 160, new JsonObject { ["title"] = "The lead's answer" }),
        ],
        Links =
        [
            new Link("task.text", "lead.task"),
            new Link("lead.toHelpers", "clerk.question"), new Link("clerk.answer", "lead.fromHelpers"),
            new Link("lead.toHelpers", "writer.question"), new Link("writer.answer", "lead.fromHelpers"),
            new Link("lead.answer", "answer.text"),
        ],
        Frames = [new Frame { Id = "team", Owner = "lead", Position = new Position(380, 360), Size = new CanvasSize(720, 384), Widgets = ["clerk", "writer"] }],
    };

    private static JsonObject OnClaude(JsonObject? more = null)
    {
        var properties = more ?? [];
        properties["credential"] = CredentialName;
        properties["model"] = Model;
        return properties;
    }

    private static WidgetNode Node(string id, string type, string? label, double x, double y, JsonObject properties) =>
        new() { Id = id, Type = type, Version = 1, Label = label, Position = new Position(x, y), Properties = properties };
}
