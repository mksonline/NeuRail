using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// Which credentials a credential field offers (R1 of M11.2a): database credentials for a widget with a query property,
/// such as Data Table, and the others (model servers) for every other widget, so a model never gets a database.
/// </summary>
public static class CredentialChoices
{
    /// <summary>The credentials a widget's credential field offers, in the session's order.</summary>
    /// <param name="session">The editor session, with the workspace's credentials.</param>
    /// <param name="descriptor">The widget's descriptor, or <see langword="null"/> for an unknown widget.</param>
    /// <returns>The names to offer.</returns>
    public static List<string> For(EditorSession session, WidgetDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(session);
        var readsData = descriptor?.Properties.Any(property => property.ValueType == QueryText.ValueType) == true;
        return [.. session.Credentials.Where(name => session.DatabaseCredentials.Contains(name) == readsData)];
    }
}
