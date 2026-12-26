using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>
/// Finds the component that edits a property from its descriptor's editor key (ARCHITECTURE §8, UI registries), so a
/// new editor is a component and a registration, never widget-specific markup (golden rule 2).
/// </summary>
public sealed class PropertyEditorRegistry
{
    private readonly Dictionary<string, Type> _editors = new(StringComparer.Ordinal)
    {
        [Editors.Text] = typeof(TextPropertyEditor),
        [Editors.MultilineText] = typeof(TextPropertyEditor),
        [Editors.Query] = typeof(TextPropertyEditor),
        [Editors.Number] = typeof(NumberPropertyEditor),
        [Editors.Toggle] = typeof(TogglePropertyEditor),
        [Editors.Select] = typeof(SelectPropertyEditor),
        [Editors.Credential] = typeof(CredentialPropertyEditor),
        [Editors.File] = typeof(FilePropertyEditor),
        [Editors.KeyValue] = typeof(KeyValuePropertyEditor),
        [Editors.Variables] = typeof(VariablesPropertyEditor),
        [Editors.Expression] = typeof(ExpressionPropertyEditor),
        [Editors.Store] = typeof(StorePropertyEditor),
        [Editors.Ontology] = typeof(OntologyPropertyEditor),
        [Editors.Assistant] = typeof(AssistantPropertyEditor),
        [Editors.Agent] = typeof(AgentPropertyEditor),
        [Editors.Role] = typeof(RolePropertyEditor),
        [Editors.RoleDials] = typeof(RoleDialsPropertyEditor),
        [Editors.Versions] = typeof(VersionsPropertyEditor),
        [Editors.Tool] = typeof(ToolPropertyEditor),
        [Editors.Tools] = typeof(ToolsPropertyEditor),
        [Editors.Path] = typeof(TextPropertyEditor),
        [Editors.Table] = typeof(TextPropertyEditor),
        [Editors.Sheet] = typeof(TextPropertyEditor),
    };

    /// <summary>Registers or replaces the editor for a key.</summary>
    /// <typeparam name="TEditor">The editor component.</typeparam>
    /// <param name="editor">The editor key, as widgets name it in <c>[Property(Editor = …)]</c>.</param>
    public void Register<TEditor>(string editor)
        where TEditor : PropertyEditorBase => _editors[editor] = typeof(TEditor);

    /// <summary>Finds the editor for a key; an unknown key gets the text editor.</summary>
    /// <param name="editor">The editor key.</param>
    /// <returns>The component type.</returns>
    public Type Find(string editor) => _editors.GetValueOrDefault(editor, typeof(TextPropertyEditor));
}
