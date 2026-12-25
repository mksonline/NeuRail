namespace NeuRail.Web.Client.Api;

/// <summary>A new or changed tool, from the administrator's tool dialog (R1.37).</summary>
/// <param name="Name">The name; it can't change once the tool exists.</param>
/// <param name="Description">What it does, at most 200 characters.</param>
/// <param name="Language">PowerShell or Python.</param>
/// <param name="Script">The script, at most 100,000 characters.</param>
/// <param name="Inputs">The declared inputs.</param>
/// <param name="Outputs">The declared outputs.</param>
/// <param name="Environment">Environment variable name → API key name.</param>
/// <param name="TimeoutSeconds">The time limit, 1 to 600 seconds.</param>
/// <param name="AllowNetwork">Whether the script may use the network.</param>
/// <param name="OnlyReads">Whether the script only reads and changes nothing; left out, it counts as changing something.</param>
public sealed record ToolInputDto(
    string Name,
    string? Description,
    ToolLanguage Language,
    string Script,
    IReadOnlyList<ToolPortDto>? Inputs = null,
    IReadOnlyList<ToolPortDto>? Outputs = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    int TimeoutSeconds = 30,
    bool AllowNetwork = false,
    bool OnlyReads = false);
