namespace NeuRail.Core.Validation;

/// <summary>The error for a widget whose type isn't known here (FCH3001): one wording for import, Check and the card (DEC-146).</summary>
public static class UnknownWidget
{
    /// <summary>Makes the error.</summary>
    /// <param name="type">The type in the file.</param>
    /// <param name="known">The types this server has, to suggest the closest.</param>
    /// <returns>The FCH3001 error, without a path.</returns>
    public static ValidationIssue Issue(string type, IEnumerable<string> known)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(known);
        var suggestion = Suggestions.Closest(type, known);
        return ValidationIssue.Error(
            IssueCodes.UnknownWidgetType,
            $"Unknown widget type \"{type}\".",
            (suggestion is null ? "Check the spelling." : $"Did you mean \"{suggestion}\"?") + " If it comes from a plugin, install the plugin first.");
    }
}
