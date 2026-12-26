using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// Which names a connection field offers (R1 of M11.2a, R10.5): database connections for a widget with a query
/// property, such as Data Table, and assistants (DEC-171) for every other widget, so a model never gets a database.
/// </summary>
public static class CredentialChoices
{
    /// <summary>Whether a widget's connection field names a database rather than an assistant.</summary>
    /// <param name="descriptor">The widget's descriptor, or <see langword="null"/> for an unknown widget.</param>
    /// <returns>Whether the widget has a query property.</returns>
    public static bool ReadsData(WidgetDescriptor? descriptor) => descriptor?.Properties.Any(property => property.ValueType == QueryText.ValueType) == true;

    /// <summary>The names a widget's connection field offers, in the session's order.</summary>
    /// <param name="session">The editor session, with the workspace's credentials.</param>
    /// <param name="descriptor">The widget's descriptor, or <see langword="null"/> for an unknown widget.</param>
    /// <returns>The names to offer.</returns>
    public static List<string> For(EditorSession session, WidgetDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(session);
        return ReadsData(descriptor) ? [.. session.Credentials.Where(session.DatabaseCredentials.Contains)] : [.. session.Assistants];
    }
}
