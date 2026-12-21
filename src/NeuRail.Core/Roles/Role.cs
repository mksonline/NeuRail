using System.Globalization;
using System.Text;

namespace NeuRail.Core.Roles;

/// <summary>
/// A ready-made way of working for a chat model (R1.52, DEC-049): a name, one sentence on what it is good at, the
/// instructions behind it and two or three dials. An assistant picks a role, and LLM Chat can override it; the role
/// becomes the start of the system prompt.
/// </summary>
/// <param name="Id">The id stored in assistants and workflows, such as <c>data-analyst</c>.</param>
/// <param name="Name">The name people see, such as "Data Analyst".</param>
/// <param name="GoodAt">One sentence on what the role is good at.</param>
/// <param name="Instructions">The instructions, written to the model in the second person.</param>
/// <param name="Dials">The role's dials, in the order they show.</param>
public sealed record Role(string Id, string Name, string GoodAt, string Instructions, IReadOnlyList<RoleDial> Dials)
{
    /// <summary>
    /// Writes the role's system prompt: its instructions, then one line per dial with the chosen level. A dial that
    /// isn't set, or is set outside 1 to 5, uses its default.
    /// </summary>
    /// <param name="levels">Dial levels by dial id, ignoring case; dials of other roles are ignored.</param>
    /// <returns>The system prompt.</returns>
    public string SystemPrompt(IReadOnlyDictionary<string, string>? levels = null)
    {
        var prompt = new StringBuilder(Instructions);
        foreach (var dial in Dials)
        {
            var level = dial.LevelFrom(levels);
            prompt.Append('\n').Append(dial.Describe(level));
        }

        return prompt.ToString();
    }
}

/// <summary>A dial of a role: a scale from 1 to 5 between two plain-word ends.</summary>
/// <param name="Id">The id stored with the level, such as <c>depth</c>.</param>
/// <param name="Label">The label people see, such as "Depth".</param>
/// <param name="Low">What level 1 means, such as "a quick look".</param>
/// <param name="High">What level 5 means, such as "thorough".</param>
public sealed record RoleDial(string Id, string Label, string Low, string High)
{
    /// <summary>The lowest level.</summary>
    public const int MinLevel = 1;

    /// <summary>The highest level.</summary>
    public const int MaxLevel = 5;

    /// <summary>The level a dial has until someone moves it.</summary>
    public const int DefaultLevel = 3;

    /// <summary>Reads this dial's level from stored levels.</summary>
    /// <param name="levels">Dial levels by dial id, as text.</param>
    /// <returns>The level, or <see cref="DefaultLevel"/> when it is missing or not a whole number from 1 to 5.</returns>
    public int LevelFrom(IReadOnlyDictionary<string, string>? levels)
    {
        var text = levels?.FirstOrDefault(pair => string.Equals(pair.Key, Id, StringComparison.OrdinalIgnoreCase)).Value;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level is >= MinLevel and <= MaxLevel
            ? level
            : DefaultLevel;
    }

    /// <summary>Describes a level to the model, such as "Depth: 4 of 5 (1 is a quick look, 5 is thorough)."</summary>
    /// <param name="level">The level, from 1 to 5.</param>
    /// <returns>The sentence.</returns>
    public string Describe(int level) =>
        string.Create(CultureInfo.InvariantCulture, $"{Label}: {level} of {MaxLevel} (1 is {Low}, {MaxLevel} is {High}).");
}
