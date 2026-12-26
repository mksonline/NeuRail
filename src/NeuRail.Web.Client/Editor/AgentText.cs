using NeuRail.Core.Model;
using NeuRail.Core.Roles;

namespace NeuRail.Web.Client.Editor;

/// <summary>Says an agent in a line, for the agent picker and the Agent card.</summary>
public static class AgentText
{
    /// <summary>What an agent is, in a line: its assistant and model, its role and how many tools it has.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>Such as <c>Local · qwen3 · Analyst · 2 tools</c>.</returns>
    public static string Summary(AgentDefinition agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        string?[] parts =
        [
            string.IsNullOrWhiteSpace(agent.Assistant) ? "no assistant" : agent.Assistant,
            string.IsNullOrWhiteSpace(agent.Model) ? null : agent.Model,
            RoleCatalog.Find(agent.Role)?.Name,
            agent.Tools is { Count: > 0 } tools ? tools.Count == 1 ? "1 tool" : $"{tools.Count} tools" : null,
        ];
        return string.Join(" · ", parts.Where(part => part is not null));
    }
}
