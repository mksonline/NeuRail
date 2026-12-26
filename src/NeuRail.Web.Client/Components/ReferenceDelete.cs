using NeuRail.Core.References;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The delete confirmation of a resource that widgets refer to by name, a variable or an API key (section K): it names
/// the projects whose saved workflows still use the resource.
/// </summary>
public static class ReferenceDelete
{
    /// <summary>Asks whether to delete a variable or an API key, naming the projects that still use it.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="syntax">How widgets refer to the resource, such as <see cref="ReferenceSyntax.Variable"/>.</param>
    /// <param name="name">The resource's name.</param>
    /// <param name="projects">The projects whose saved workflows refer to it.</param>
    /// <param name="also">What else goes with it, as a sentence; <see langword="null"/> for nothing.</param>
    /// <param name="resource">What the page calls it, when that isn't the reference's own word: a <c>$api:</c> name is a credential on its page.</param>
    /// <returns><see langword="true"/> when the user chose Delete.</returns>
    public static async Task<bool> ConfirmAsync(IDialogService dialogs, ReferenceSyntax syntax, string name, IReadOnlyList<string> projects, string? also = null, string? resource = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(projects);
        var use = projects.Count == 0
            ? "No saved project uses it."
            : $"These projects still use {syntax.Reference(name)}, which will stop working: {string.Join(", ", projects)}.";
        var answer = await dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = $"Delete {resource ?? syntax.Resource}",
            Message = $"Delete \"{name}\"? {use}{(also is null ? string.Empty : $" {also}")} This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        return answer == true;
    }
}
