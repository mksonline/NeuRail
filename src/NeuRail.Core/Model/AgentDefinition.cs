using System.Text.Json.Serialization;
using NeuRail.Core.Roles;
using NeuRail.Core.Security;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Model;

/// <summary>
/// An agent of a project (R10.6, DEC-172): a worker that is prepared once and used by any workflow of the project. It
/// says which assistant and model do the thinking, who it is (role, instructions, creativity), what it may use (tools)
/// and where it stops (reply length, steps, tokens, asking first). It is kept in the project's Configuration and
/// exported with it; it names an assistant and never holds a secret. An agent runs nothing by itself: a widget that is
/// given one does the work with it.
/// </summary>
public sealed record AgentDefinition
{
    /// <summary>The most agents of one project.</summary>
    public const int MaxPerProject = 200;

    /// <summary>The longest name, in characters.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The longest "what it is for", in characters.</summary>
    public const int MaxPurposeLength = 500;

    /// <summary>The longest instructions, in characters.</summary>
    public const int MaxInstructionsLength = 20_000;

    /// <summary>The longest model name, in characters.</summary>
    public const int MaxModelLength = 200;

    /// <summary>The steps an agent may take when it sets none.</summary>
    public const int DefaultSteps = 10;

    /// <summary>The most steps an agent may be given.</summary>
    public const int MostSteps = 50;

    /// <summary>The tokens all requests of one piece of work may take when the agent sets none.</summary>
    public const int DefaultTokens = 50_000;

    /// <summary>The fewest tokens an agent may be given.</summary>
    public const int FewestTokens = 1000;

    /// <summary>The most tokens an agent may be given.</summary>
    public const int MostTokens = 10_000_000;

    /// <summary>The name widgets pick it by; one of a kind in its project, ignoring case.</summary>
    public required string Name { get; init; }

    /// <summary>What it is for, in a sentence: people choose by it, and so does a lead that shares work out.</summary>
    public string? Purpose { get; init; }

    /// <summary>The assistant that does the thinking, by name; the workspace holds its provider, address and credential.</summary>
    public string? Assistant { get; init; }

    /// <summary>The model, such as <c>llama3.2</c>; the assistant's first model when <see langword="null"/>.</summary>
    public string? Model { get; init; }

    /// <summary>The id of its role (<see cref="RoleCatalog"/>), if it has one.</summary>
    public string? Role { get; init; }

    /// <summary>The role's dial levels by dial id, as text from 1 to 5.</summary>
    public IReadOnlyDictionary<string, string>? RoleDials { get; init; }

    /// <summary>Instructions of its own, added after the role's.</summary>
    public string? Instructions { get; init; }

    /// <summary>Its creativity: the temperature, from 0 to 2; the provider's own when <see langword="null"/>.</summary>
    public double? Temperature { get; init; }

    /// <summary>The tools of the workspace it may call, by name, and no others (DEC-138).</summary>
    public IReadOnlyList<string>? Tools { get; init; }

    /// <summary>The most tokens a reply may have; the provider's own limit when <see langword="null"/>.</summary>
    public int? MaxOutputTokens { get; init; }

    /// <summary>The most tool calls of one piece of work; <see cref="DefaultSteps"/> when <see langword="null"/>.</summary>
    public int? MaxSteps { get; init; }

    /// <summary>The most tokens all requests of one piece of work may take; <see cref="DefaultTokens"/> when <see langword="null"/>.</summary>
    public int? MaxTokens { get; init; }

    /// <summary>
    /// Whether it asks before every call of a tool. It always asks before a tool that may change something, whatever
    /// this says (DEC-141).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AskBeforeEveryCall { get; init; }

    /// <summary>The steps it may take.</summary>
    [JsonIgnore]
    public int Steps => MaxSteps ?? DefaultSteps;

    /// <summary>The tokens it may take.</summary>
    [JsonIgnore]
    public int Tokens => MaxTokens ?? DefaultTokens;

    /// <summary>Whether it lists a tool, so the work it is given may act outside the run and may ask first.</summary>
    [JsonIgnore]
    public bool HasTools => Tools is { Count: > 0 };

    /// <summary>What is wrong with the agent, or <see langword="null"/>.</summary>
    /// <returns>A sentence for the user.</returns>
    public string? Problem()
    {
        var name = Name?.Trim() ?? string.Empty;
        return name.Length is 0 or > MaxNameLength || name != Name || name.Any(char.IsControl)
            ? $"An agent's name has 1 to {MaxNameLength} characters on one line, with no space before or after."
            : SetupProblem(name) ?? InstructionsProblem(name) ?? ToolsProblem(name) ?? LimitsProblem(name);
    }

    // The four parts of Problem, in the order it says them: what the agent is, what it is told, what it may use, how far it goes.
    private string? SetupProblem(string name) =>
        OffOneLine(Purpose, MaxPurposeLength) ? $"Keep what {name} is for to {MaxPurposeLength} characters on one line."
        : OffOneLine(Assistant, ProjectConfiguration.MaxNameLength) ? $"The assistant of {name} isn't a name an assistant can have."
        : OffOneLine(Model, MaxModelLength) ? $"Keep the model of {name} to {MaxModelLength} characters on one line."
        : !string.IsNullOrWhiteSpace(Role) && RoleCatalog.Find(Role) is null ? $"\"{Role}\" isn't a role. Pick one of: {string.Join(", ", RoleCatalog.Starter.Select(role => role.Id))}."
        : RoleDials is { Count: > 20 } || RoleDials?.Any(dial => dial.Key.Length > 50 || dial.Value is null || dial.Value.Length > 10) == true ? $"The role dials of {name} aren't dials of a role."
        : null;

    private string? InstructionsProblem(string name) =>
        Instructions?.Length > MaxInstructionsLength ? $"Keep the instructions of {name} to {MaxInstructionsLength:N0} characters."
        : Instructions is not null && SecretText.HoldsTypedSecret(Instructions) ? $"The instructions of {name} look as if they hold a secret. A project's file holds its agents, so keep it under Credentials."
        : Temperature is not (null or (>= 0 and <= 2)) ? $"The creativity of {name} goes from 0 to 2."
        : null;

    private string? ToolsProblem(string name) =>
        Tools?.Count > ToolRef.MaxPerWidget ? $"{name} lists at most {ToolRef.MaxPerWidget} tools."
        : Tools?.Any(tool => string.IsNullOrWhiteSpace(tool) || tool.Length > ProjectConfiguration.MaxNameLength || tool.Any(char.IsControl)) == true ? $"A tool {name} lists has no name a tool can have."
        : Tools is not null && Tools.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Tools.Count ? $"{name} lists a tool twice."
        : null;

    private string? LimitsProblem(string name) =>
        MaxOutputTokens is < 1 ? $"The reply length of {name} is at least 1 token."
        : MaxSteps is < 1 or > MostSteps ? $"{name} may take from 1 to {MostSteps} steps."
        : MaxTokens is < FewestTokens or > MostTokens ? $"{name} may take from {FewestTokens:N0} to {MostTokens:N0} tokens."
        : null;

    // A text that is longer than it may be, or that doesn't stay on one line.
    private static bool OffOneLine(string? text, int most) => text?.Length > most || text?.Any(char.IsControl) == true;

    /// <summary>
    /// The agent with everything brought within what <see cref="Problem"/> allows, for an agent made from settings
    /// nobody checked, as an upgrade makes one (DEC-172): numbers go into their range, a text that is too long is cut, and
    /// what can't be kept is left out, such as an unknown role or instructions that look as if they hold a secret.
    /// </summary>
    /// <returns>This agent when nothing is wrong with it, else one <see cref="Problem"/> finds nothing wrong with.</returns>
    public AgentDefinition Fitted()
    {
        if (Problem() is null)
        {
            return this;
        }

        var role = !string.IsNullOrWhiteSpace(Role) && RoleCatalog.Find(Role) is not null ? Role : null;
        var instructions = Instructions?.Length > MaxInstructionsLength ? Instructions[..MaxInstructionsLength] : Instructions;
        var tools = (Tools ?? [])
            .Where(tool => !string.IsNullOrWhiteSpace(tool) && tool.Length <= ProjectConfiguration.MaxNameLength && !tool.Any(char.IsControl))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(ToolRef.MaxPerWidget)
            .ToList();
        return this with
        {
            Name = FreeName(null, Name ?? string.Empty),
            Purpose = Line(Purpose) is { Length: > 0 } purpose ? (purpose.Length > MaxPurposeLength ? purpose[..MaxPurposeLength].TrimEnd() : purpose) : null,
            Assistant = Assistant?.Length > ProjectConfiguration.MaxNameLength || Assistant?.Any(char.IsControl) == true ? null : Assistant,
            Model = Model?.Length > MaxModelLength || Model?.Any(char.IsControl) == true ? null : Model,
            Role = role,
            RoleDials = role is null || RoleDials is { Count: > 20 } || RoleDials?.Any(dial => dial.Key.Length > 50 || dial.Value is null || dial.Value.Length > 10) == true ? null : RoleDials,
            Instructions = instructions is not null && SecretText.HoldsTypedSecret(instructions) ? null : instructions,
            Temperature = Temperature is { } temperature && double.IsFinite(temperature) ? Math.Clamp(temperature, 0, 2) : null,
            Tools = tools.Count == 0 ? null : tools,
            MaxOutputTokens = MaxOutputTokens is < 1 ? null : MaxOutputTokens,
            MaxSteps = MaxSteps is { } steps ? Math.Clamp(steps, 1, MostSteps) : null,
            MaxTokens = MaxTokens is { } tokens ? Math.Clamp(tokens, FewestTokens, MostTokens) : null,
        };

        static string? Line(string? text) => text is null ? null : new string([.. text.Select(character => char.IsControl(character) ? ' ' : character)]).Trim();
    }

    /// <summary>Whether another agent does the same work with the same means: everything but the name is the same.</summary>
    /// <param name="other">The other agent.</param>
    /// <returns><see langword="true"/> when one can stand for the other.</returns>
    public bool SameWorkAs(AgentDefinition other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Text(Purpose) == Text(other.Purpose)
            && string.Equals(Text(Assistant), Text(other.Assistant), StringComparison.OrdinalIgnoreCase)
            && Text(Model) == Text(other.Model)
            && Text(Role) == Text(other.Role)
            && Dials(RoleDials).SequenceEqual(Dials(other.RoleDials))
            && Text(Instructions) == Text(other.Instructions)
            && Nullable.Equals(Temperature, other.Temperature)
            && (Tools ?? []).SequenceEqual(other.Tools ?? [], StringComparer.OrdinalIgnoreCase)
            && MaxOutputTokens == other.MaxOutputTokens
            && Steps == other.Steps
            && Tokens == other.Tokens
            && AskBeforeEveryCall == other.AskBeforeEveryCall;

        static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? string.Empty : value;
        static IEnumerable<(string, string)> Dials(IReadOnlyDictionary<string, string>? dials) =>
            (dials ?? new Dictionary<string, string>()).OrderBy(dial => dial.Key, StringComparer.Ordinal).Select(dial => (dial.Key, dial.Value));
    }

    /// <summary>What is wrong with a project's agents together: too many, or a name twice.</summary>
    /// <param name="agents">The agents.</param>
    /// <returns>A sentence for the user, or <see langword="null"/>.</returns>
    public static string? ProblemOf(IReadOnlyList<AgentDefinition> agents)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (agents.Count > MaxPerProject)
        {
            return $"A project holds at most {MaxPerProject} agents.";
        }

        return agents.Where(agent => agent is not null).GroupBy(agent => agent.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice
            ? $"The project has two agents named {twice.Key}."
            : null;
    }

    /// <summary>Finds an agent by name, ignoring case.</summary>
    /// <param name="agents">The project's agents, or <see langword="null"/>.</param>
    /// <param name="name">The name.</param>
    /// <returns>The agent, or <see langword="null"/>.</returns>
    public static AgentDefinition? Find(IReadOnlyList<AgentDefinition>? agents, string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : agents?.FirstOrDefault(agent => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A name for a new agent of a project: the wanted one if it is free, or it with the first number that makes it one
    /// of its own.
    /// </summary>
    /// <param name="agents">The agents the project has.</param>
    /// <param name="wanted">The name to start from.</param>
    /// <returns>A name no agent of the project has.</returns>
    public static string FreeName(IReadOnlyList<AgentDefinition>? agents, string wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var clean = new string([.. wanted.Where(character => !char.IsControl(character))]).Trim();
        clean = clean.Length == 0 ? "Agent" : clean.Length > MaxNameLength ? clean[..MaxNameLength].Trim() : clean;
        var made = clean;
        for (var number = 2; Find(agents, made) is not null; number++)
        {
            var tail = " " + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            made = (clean.Length + tail.Length > MaxNameLength ? clean[..(MaxNameLength - tail.Length)].TrimEnd() : clean) + tail;
        }

        return made;
    }

    /// <inheritdoc />
    public override string ToString() => Name ?? string.Empty;
}
