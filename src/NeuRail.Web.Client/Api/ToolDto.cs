namespace NeuRail.Web.Client.Api;

/// <summary>
/// A tool of the workspace (R1.37, DEC-033). Every member sees the script, because a project confirms a tool after
/// reading it; only the administrator adds or changes one. The environment maps variable names to API key names,
/// never to values.
/// </summary>
/// <param name="Id">The tool id.</param>
/// <param name="Name">The name Run Tool refers to.</param>
/// <param name="Description">What it does.</param>
/// <param name="Language">PowerShell or Python.</param>
/// <param name="Script">The script.</param>
/// <param name="Inputs">The declared inputs: the script reads them as a JSON object on standard input.</param>
/// <param name="Outputs">The declared outputs: one is the script's printed text; several are a JSON object it prints.</param>
/// <param name="Environment">Environment variable name → API key name.</param>
/// <param name="TimeoutSeconds">The time limit, 1 to 600 seconds.</param>
/// <param name="AllowNetwork">Whether the script may use the network.</param>
/// <param name="ScriptHash">The hash a project confirms; it changes with the script, language, network, environment or <paramref name="OnlyReads"/>.</param>
/// <param name="CreatedAt">When it was added (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
/// <param name="OnlyReads">Whether the administrator says it only reads; otherwise it counts as changing something.</param>
public sealed record ToolDto(
    Guid Id,
    string Name,
    string? Description,
    ToolLanguage Language,
    string Script,
    IReadOnlyList<ToolPortDto> Inputs,
    IReadOnlyList<ToolPortDto> Outputs,
    IReadOnlyDictionary<string, string> Environment,
    int TimeoutSeconds,
    bool AllowNetwork,
    string ScriptHash,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool OnlyReads = false);
