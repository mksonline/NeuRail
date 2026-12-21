using NeuRail.Core.Descriptors;

namespace NeuRail.Core.Validation;

/// <summary>
/// The warning for a widget saved by a newer version of its type than this server has (FCH3012, R4.17, DEC-120): one
/// wording for import, Check and the card, so the browser's instant check and the server's say the same thing once.
/// </summary>
public static class NewerVersion
{
    /// <summary>Makes the warning.</summary>
    /// <param name="widgetId">The widget instance id.</param>
    /// <param name="savedVersion">The version in the file.</param>
    /// <param name="descriptor">The widget type as this server has it.</param>
    /// <returns>The FCH3012 warning, without a path.</returns>
    public static ValidationIssue Issue(string widgetId, int savedVersion, WidgetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return ValidationIssue.Warning(
            IssueCodes.WidgetNewerVersion,
            $"Widget \"{widgetId}\" was saved by version {savedVersion} of {descriptor.Name}; this server has version {descriptor.Version}.",
            "Update NeuRail, or the package the widget comes from. Until then, settings the newer version added are unknown here, and saving keeps the widget as it is.");
    }
}
