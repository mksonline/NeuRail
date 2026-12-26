using MudBlazor;

namespace NeuRail.Web.Client.Layout;

/// <summary>
/// The app's sections in navigation order (owner decisions Q10 and Q11). Every section has its page since M8; Ontologies came last, in M11.2b.
/// </summary>
public static class AppSections
{
    /// <summary>Every section, in the order the navigation shows them.</summary>
    public static IReadOnlyList<AppSection> All { get; } =
    [
        new("projects", "Projects", Icons.Material.Filled.AccountTree, "Build workflows from widgets: load documents, prompt a model and get the result."),
        new("executions", "Executions", Icons.Material.Filled.PlayCircle, "Every run of every project, newest first: its status, start time and duration, each widget's result and any errors."),
        new("assistants", "Assistants", Icons.Material.Filled.SmartToy, "The AIs this workspace can use: a provider, where it is, its models and the credential it sends. Widgets pick one by name."),
        new("marketplace", "Marketplace", Icons.Material.Filled.Storefront, "Starter templates and your own, saved from a project with Save as template. Use one to start a new project."),
        new("tools", "Tools", Icons.Material.Filled.Build, "Your own PowerShell and Python scripts, run by the Run Tool and Agent widgets with time and output limits. Off until the administrator turns them on."),
        new("credentials", "Credentials", Icons.Material.Filled.Key, "The vault: each secret with the hosts it may go to and its limits, used by an assistant or as $api:Name. Database connections are here too. Secrets are encrypted on the server and never shown again."),
        new("variables", "Variables", Icons.Material.Filled.DataObject, "Workspace values used in any widget's text as $var:Name: static ones you type, runtime ones a run sets."),
        new("document-stores", "Document Stores", Icons.Material.Filled.FolderCopy, "Folders on this server, on network shares, in OneDrive or Google Drive, or files you upload, that widgets read from, or add to, as $store:Name."),
        new("ontologies", "Ontologies", Icons.Material.Filled.Hub, "Descriptions of your databases and files: the things in them, their details and links. Queries read only what you confirmed."),
    ];

    /// <summary>Finds the section of a page address.</summary>
    /// <param name="relativePath">The address relative to the app, such as <c>tools</c> or <c>tools?x=1</c>.</param>
    /// <returns>The section, or <see langword="null"/> when no section has that address.</returns>
    public static AppSection? Find(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var path = relativePath.Split('?', '#')[0].Trim('/');

        // API keys are the vault's credentials (DEC-171): the old address shows the same page.
        path = string.Equals(path, "api-keys", StringComparison.OrdinalIgnoreCase) ? "credentials" : path;
        return All.FirstOrDefault(section => string.Equals(section.Href, path, StringComparison.OrdinalIgnoreCase));
    }
}
