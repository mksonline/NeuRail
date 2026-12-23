using System.Text.Json.Nodes;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// What a widget reads its data from, by its descriptor's editors (its database, store and path fields), never by its
/// type (golden rule 2).
/// </summary>
internal static class WidgetSources
{
    /// <summary>A widget's source: its database credential, or its store with the path inside it.</summary>
    /// <param name="node">The widget.</param>
    /// <param name="session">The editor's session, which knows the database credentials.</param>
    /// <returns>The source; <see langword="null"/> when the widget has none, or it isn't set.</returns>
    public static OntologySourceDto? Of(EditorNode node, EditorSession session)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(session);
        if (Text(node, Editors.Credential) is { } credential && session.DatabaseCredentials.Contains(credential))
        {
            return new OntologySourceDto(credential);
        }

        return Text(node, Editors.Store) is { } store && ReferenceSyntax.Store.ReferencedNames(store) is [_] ? new OntologySourceDto(store, Text(node, Editors.Path)) : null;
    }

    /// <summary>The text of a widget's first field with an editor.</summary>
    /// <param name="node">The widget.</param>
    /// <param name="editor">The editor, one of <see cref="Editors"/>.</param>
    /// <returns>The trimmed text; <see langword="null"/> when there is no such field, or it is empty.</returns>
    public static string? Text(EditorNode node, string editor)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Descriptor?.Properties.FirstOrDefault(property => property.Editor == editor) is { } property
            && node.ValueOf(property) is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
    }
}
