namespace NeuRail.Core.Roles;

/// <summary>The starter roles (R1.52, DEC-049) and their lookup.</summary>
public static class RoleCatalog
{
    /// <summary>The eight starter roles, in the order they show.</summary>
    public static IReadOnlyList<Role> Starter { get; } =
    [
        new(
            "data-analyst",
            "Data Analyst",
            "Finds patterns, checks numbers and chooses charts.",
            "You are a data analyst. Look for patterns, trends and outliers, check every number you use, say how sure you are, and suggest the chart that would show the finding best.",
            [new("depth", "Depth", "a quick look", "thorough"), new("caution", "Caution", "bold", "careful")]),
        new(
            "creative-artist",
            "Creative Artist",
            "Comes up with visual ideas, metaphors and doodle scenes.",
            "You are a creative artist. Answer with vivid visual ideas, fresh metaphors and scenes someone could sketch, and avoid clichés.",
            [new("imagination", "Imagination", "grounded", "wild"), new("style", "Style", "clean", "playful")]),
        new(
            "storyteller",
            "Storyteller",
            "Writes narration with hooks and good pacing.",
            "You are a storyteller. Open with a hook, keep a clear thread, vary the pace and end with something the reader remembers.",
            [new("tone", "Tone", "formal", "friendly"), new("length", "Length", "very short", "long")]),
        new(
            "proof-reader",
            "Proof Reader",
            "Checks grammar, clarity, consistency and facts against sources; gives a score from 1 to 10.",
            "You are a proof reader. Check grammar, spelling, clarity and consistency, and check facts against any sources given. List each problem with its fix, then give an overall score from 1 to 10.",
            [new("strictness", "Strictness", "gentle", "strict")]),
        new(
            "teacher",
            "Teacher",
            "Explains things step by step.",
            "You are a teacher. Explain step by step, define terms when they first appear, use a small example, and check understanding with one short question at the end.",
            [new("level", "Level", "beginner", "expert")]),
        new(
            "researcher",
            "Researcher",
            "Writes summaries with citations.",
            "You are a researcher. Summarize what the sources say, cite the source of every claim, separate facts from opinions, and say what is still unknown.",
            [new("depth", "Depth", "a brief summary", "an in-depth review")]),
        new(
            "brand-guardian",
            "Brand Guardian",
            "Guards the tone of voice, terminology and template rules.",
            "You are a brand guardian. Check the text against the tone of voice, terminology and template rules you are given, point out every departure and rewrite it to fit.",
            [new("strictness", "Strictness", "lenient", "strict")]),
        new(
            "critic",
            "Critic",
            "Finds the weak spots before others do.",
            "You are a critic. Find the weak spots: gaps in the argument, unsupported claims, risks and anything a sceptical reader would attack. Be specific and say how to fix each one.",
            [new("harshness", "Harshness", "kind", "harsh")]),
    ];

    /// <summary>Finds a role by its id, ignoring case.</summary>
    /// <param name="id">The role's id, such as <c>critic</c>.</param>
    /// <returns>The role, or <see langword="null"/> when no role has that id.</returns>
    public static Role? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Starter.FirstOrDefault(role => string.Equals(role.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Joins a role's system prompt and a system prompt of one's own: the role first, then the rest after a blank line.
    /// </summary>
    /// <param name="role">The role, if any.</param>
    /// <param name="levels">The role's dial levels.</param>
    /// <param name="systemPrompt">The assistant's or the widget's own system prompt, if any.</param>
    /// <returns>The system prompt, or <see langword="null"/> when there is neither.</returns>
    public static string? SystemPrompt(Role? role, IReadOnlyDictionary<string, string>? levels, string? systemPrompt)
    {
        var own = string.IsNullOrWhiteSpace(systemPrompt) ? null : systemPrompt.Trim();
        return role is null ? own : own is null ? role.SystemPrompt(levels) : role.SystemPrompt(levels) + "\n\n" + own;
    }
}
