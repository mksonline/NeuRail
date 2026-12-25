namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace tool (R1.37, DEC-033): a PowerShell or Python script that Run Tool runs as a separate process. Only the
/// administrator adds or edits tools. Workflows refer to a tool by name (<c>ToolRef</c>), so an export carries no script.
/// </summary>
public sealed class Tool : IWorkspaceOwned
{
    /// <summary>The longest name: the variable name rule's limit.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest script, in characters.</summary>
    public const int MaxScriptLength = 100_000;

    /// <summary>The longest JSON of the declared inputs, outputs or environment.</summary>
    public const int MaxDeclarationLength = 4000;

    /// <summary>The longest time limit a tool may declare, in seconds.</summary>
    public const int MaxTimeoutSeconds = 600;

    /// <summary>The tool's id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name widgets use (the variable name rule, unique in the workspace whatever its case).</summary>
    public required string Name { get; set; }

    /// <summary>What the tool does, shown on the Tools page and in Run Tool's picker.</summary>
    public string? Description { get; set; }

    /// <summary>The script's language, which picks the interpreter.</summary>
    public ToolLanguage Language { get; set; }

    /// <summary>The script.</summary>
    public string Script { get; set; } = string.Empty;

    /// <summary>The declared inputs as JSON: <c>[{ "name": …, "description": … }]</c>.</summary>
    public string Inputs { get; set; } = "[]";

    /// <summary>The declared outputs as JSON, the same shape as <see cref="Inputs"/>.</summary>
    public string Outputs { get; set; } = "[]";

    /// <summary>The environment variables that receive API keys, as JSON: <c>{ "OPENAI_KEY": "OpenAIKey" }</c>.</summary>
    public string Environment { get; set; } = "{}";

    /// <summary>The time limit of one run, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Whether the tool may use the network; off by default (DEC-033).</summary>
    public bool AllowNetwork { get; set; }

    /// <summary>
    /// Whether an administrator says the script only reads: it changes nothing outside its run (R7.4, DEC-138). Off unless
    /// they say so, and part of <see cref="ScriptHash"/> when on, because an agent asks before a tool that changes something.
    /// </summary>
    public bool OnlyReads { get; set; }

    /// <summary>
    /// A hash of what the tool runs and may reach (language, script, network, environment): a project confirms a tool
    /// for this hash, so a changed script needs a new confirmation.
    /// </summary>
    public string ScriptHash { get; set; } = string.Empty;

    /// <summary>When the tool was added.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the tool last changed.</summary>
    public DateTime UpdatedAt { get; set; }
}

/// <summary>The language of a tool's script.</summary>
public enum ToolLanguage
{
    /// <summary>PowerShell 7 (<c>pwsh</c>).</summary>
    PowerShell,

    /// <summary>Python 3 (<c>python3</c> or <c>python</c>).</summary>
    Python,
}

/// <summary>
/// A project's confirmation that it may run a tool as it is now (DEC-033): the first run of a tool in a project, and
/// the first run after its script changes, ask the user first.
/// </summary>
public sealed class ToolConfirmation : IWorkspaceOwned
{
    /// <summary>The confirmation's id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project that may run the tool.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The tool.</summary>
    public Guid ToolId { get; set; }

    /// <summary>The <see cref="Tool.ScriptHash"/> that was confirmed.</summary>
    public required string ScriptHash { get; set; }

    /// <summary>When it was confirmed.</summary>
    public DateTime ConfirmedAt { get; set; }
}
