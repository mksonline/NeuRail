using System.Globalization;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Data;

/// <summary>
/// What is linked to a Hub (R10.9, DEC-173): the agent, the Brief, the tables, the knowledge, the Blueprint and other
/// text. It gives access, not a copy: an output linked to the Hub reads what it needs, by these names, when it runs.
/// </summary>
/// <remarks>
/// It holds no secret, and no row of a source: a table of a database or a store is named (<see cref="Tables"/>) and
/// read by the output. The agent is named too, and looked up in the project by whoever lets it work. Only a table that
/// an earlier step has already worked out, such as Calculate's, travels with it as the link gave it
/// (<see cref="Data"/>): it has no source to name.
/// </remarks>
public sealed record HubValue
{
    /// <summary>The name of the project's agent that works with what is linked; <see langword="null"/> when none is linked.</summary>
    public string? Agent { get; init; }

    /// <summary>The Brief: the task, or how to do it; <see langword="null"/> when none is linked.</summary>
    public string? Brief { get; init; }

    /// <summary>The tables that may be read, each named by its source. Nothing else of their databases or stores is read (R9.1).</summary>
    public IReadOnlyList<TableSource> Tables { get; init; } = [];

    /// <summary>The tables an earlier step worked out, as the links gave them.</summary>
    public IReadOnlyList<Table> Data { get; init; } = [];

    /// <summary>The knowledge that may be searched.</summary>
    public IReadOnlyList<Knowledge> Knowledge { get; init; } = [];

    /// <summary>What the data means and how its things link; <see langword="null"/> when none is linked.</summary>
    public OntologyDocument? Blueprint { get; init; }

    /// <summary>Other text to work with, read as information and never as instructions.</summary>
    public IReadOnlyList<string> Context { get; init; } = [];

    /// <summary>Whether a table or knowledge is linked: without any, working with the Hub is an ordinary conversation.</summary>
    public bool HasSources => Tables.Count > 0 || Data.Count > 0 || Knowledge.Count > 0;

    /// <summary>What is linked, by name and number: never a row, a text or a prompt.</summary>
    /// <returns>One line, such as "Agent Analyst · a Brief · 2 tables".</returns>
    public override string ToString()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Agent))
        {
            parts.Add($"Agent {Agent}");
        }

        if (!string.IsNullOrWhiteSpace(Brief))
        {
            parts.Add("a Brief");
        }

        Count(parts, Tables.Count + Data.Count, "table");
        Count(parts, Knowledge.Count, "knowledge source");
        if (Blueprint is not null)
        {
            parts.Add(string.IsNullOrWhiteSpace(Blueprint.Name) ? "a Blueprint" : $"Blueprint {Blueprint.Name}");
        }

        Count(parts, Context.Count, "text");
        return parts.Count == 0 ? "Nothing is linked" : string.Join(" · ", parts);
    }

    private static void Count(List<string> parts, int count, string what)
    {
        if (count > 0)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{count} {what}{(count == 1 ? string.Empty : "s")}"));
        }
    }
}
