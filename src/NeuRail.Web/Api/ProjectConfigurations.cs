using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Variables;

namespace NeuRail.Web.Api;

/// <summary>Stores, reads and checks a project's Configuration (R1.24, <see cref="ProjectConfiguration"/>).</summary>
internal static class ProjectConfigurations
{
    /// <summary>Reads a stored Configuration; none, or unreadable JSON, reads as <see langword="null"/>.</summary>
    /// <param name="json">The stored JSON.</param>
    /// <returns>The Configuration, or <see langword="null"/>.</returns>
    public static ProjectConfiguration? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, NeuRailJsonContext.Default.ProjectConfiguration);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes a Configuration for storing; an empty one is stored as none.</summary>
    /// <param name="configuration">The Configuration.</param>
    /// <returns>The JSON, or <see langword="null"/>.</returns>
    public static string? Write(ProjectConfiguration? configuration) =>
        configuration is null || configuration.IsEmpty() ? null : JsonSerializer.Serialize(Clean(configuration), NeuRailJsonContext.Default.ProjectConfiguration);

    /// <summary>The Configuration with names trimmed, blank names and duplicates removed, and a blank default assistant cleared.</summary>
    /// <param name="configuration">The Configuration.</param>
    /// <returns>The cleaned Configuration.</returns>
    public static ProjectConfiguration Clean(ProjectConfiguration configuration) => configuration with
    {
        DefaultAssistant = ApiEndpoints.Optional(configuration.DefaultAssistant),
        Credentials = Names(configuration.Credentials),
        Assistants = Names(configuration.Assistants),
        Stores = Names(configuration.Stores),
        Variables = configuration.Variables is { Count: > 0 } variables ? [.. variables.Select(variable => variable with { Name = variable.Name.Trim() })] : null,
        Agents = configuration.Agents is { Count: > 0 } agents ? [.. agents.Select(Clean)] : null,
    };

    // An agent as it is stored: nothing where nothing is set, so two that do the same work read the same.
    private static AgentDefinition Clean(AgentDefinition agent) => agent with
    {
        Name = agent.Name.Trim(),
        Purpose = ApiEndpoints.Optional(agent.Purpose),
        Assistant = ApiEndpoints.Optional(agent.Assistant),
        Model = ApiEndpoints.Optional(agent.Model),
        Role = ApiEndpoints.Optional(agent.Role),
        RoleDials = string.IsNullOrWhiteSpace(agent.Role) || agent.RoleDials is not { Count: > 0 } ? null : agent.RoleDials,
        Instructions = string.IsNullOrWhiteSpace(agent.Instructions) ? null : agent.Instructions,
        Tools = agent.Tools is { Count: > 0 } tools ? [.. tools.Select(tool => tool.Trim())] : null,
    };

    /// <summary>Checks a Configuration from the browser.</summary>
    /// <param name="configuration">The Configuration.</param>
    /// <param name="serverTimeoutSeconds">The server's own time per widget.</param>
    /// <returns>The problems by field.</returns>
    public static Dictionary<string, string[]> Validate(ProjectConfiguration configuration, int serverTimeoutSeconds)
    {
        var errors = new Dictionary<string, string[]>();
        if (configuration.DefaultAssistant?.Trim().Length > ProjectConfiguration.MaxNameLength)
        {
            errors["defaultAssistant"] = [$"Keep the assistant's name to {ProjectConfiguration.MaxNameLength} characters."];
        }

        var most = Math.Min(serverTimeoutSeconds, ProjectConfiguration.MaxWidgetTimeoutSeconds);
        if (configuration.WidgetTimeoutSeconds is < 1 || configuration.WidgetTimeoutSeconds > most)
        {
            errors["widgetTimeoutSeconds"] = [$"Allow from 1 to {most} seconds per widget, or leave it empty for the server's limit."];
        }

        foreach (var (field, names) in new[] { ("credentials", configuration.Credentials), ("assistants", configuration.Assistants), ("stores", configuration.Stores) })
        {
            if (names is not null && (names.Count > ProjectConfiguration.MaxNames || names.Any(name => name is null || name.Length > ProjectConfiguration.MaxNameLength)))
            {
                errors[field] = [$"List at most {ProjectConfiguration.MaxNames} names of up to {ProjectConfiguration.MaxNameLength} characters."];
            }
        }

        if (configuration.Variables is { } variables
            && (variables.Any(variable => variable is null)
                ? "Each variable needs a name and a value."
                : ProblemOf([.. variables.Select(variable => variable with { Name = variable.Name?.Trim() ?? string.Empty })])) is { } problem)
        {
            errors["variables"] = [problem];
        }

        if (configuration.Agents is { } agents
            && (agents.Any(agent => agent?.Name is null)
                ? "Each agent needs a name."
                : agents.Select(agent => Clean(agent).Problem()).FirstOrDefault(problem => problem is not null) ?? AgentDefinition.ProblemOf([.. agents.Select(Clean)])) is { } wrong)
        {
            errors["agents"] = [wrong];
        }

        return errors;
    }

    // The names as they are stored, so two that differ only in spaces are found.
    private static string? ProblemOf(List<ProjectVariable> variables) =>
        ProjectVariable.ProblemOf(variables) ?? variables.Select(variable => variable.Problem()).FirstOrDefault(problem => problem is not null);

    private static List<string>? Names(IReadOnlyList<string>? names) =>
        names is null ? null : [.. names.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
}
