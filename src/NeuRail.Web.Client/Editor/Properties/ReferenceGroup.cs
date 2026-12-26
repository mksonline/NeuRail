using NeuRail.Core.References;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>One section of the reference picker: a reference sign and the workspace's names for it (R1.50).</summary>
/// <param name="Title">The section's title, such as Variables.</param>
/// <param name="Syntax">The reference sign.</param>
/// <param name="Names">The names, sorted.</param>
/// <param name="Empty">What the section says when there are no names, with where to add one.</param>
public sealed record ReferenceGroup(string Title, ReferenceSyntax Syntax, IReadOnlyList<string> Names, string Empty)
{
    /// <summary>
    /// The sections for a text field: variables always, API keys only when the field sends its value to a server, so a
    /// key can't be put where it would reach a prompt or an output (R1.39).
    /// </summary>
    /// <param name="names">The workspace's names.</param>
    /// <param name="sendsToServer">Whether the field sends its value to a server.</param>
    /// <returns>The sections.</returns>
    public static IReadOnlyList<ReferenceGroup> ForText(WorkspaceNames names, bool sendsToServer)
    {
        ArgumentNullException.ThrowIfNull(names);
        var variables = new ReferenceGroup("Variables", ReferenceSyntax.Variable, Sorted(names.AllVariables), "No variables yet. Add one in the project's Configuration or on the Variables page.");
        return sendsToServer
            ? [variables, new ReferenceGroup("Credentials", ReferenceSyntax.ApiKey, Sorted(names.ApiKeys), "No credentials yet. Add one on the Credentials page.")]
            : [variables];
    }

    /// <summary>Appends a reference to a text, with a space before it unless the text is empty or ends in a space.</summary>
    /// <param name="text">The text.</param>
    /// <param name="reference">The reference, such as <c>$var:Audience</c>.</param>
    /// <returns>The new text.</returns>
    public static string Append(string? text, string reference) =>
        string.IsNullOrEmpty(text) || char.IsWhiteSpace(text[^1]) ? $"{text}{reference}" : $"{text} {reference}";

    private static string[] Sorted(IEnumerable<string> names) => [.. names.Order(StringComparer.OrdinalIgnoreCase)];
}
