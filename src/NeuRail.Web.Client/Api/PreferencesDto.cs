namespace NeuRail.Web.Client.Api;

/// <summary>The signed-in user's preferences, remembered on every device they sign in from (DEC-028).</summary>
/// <param name="Theme">The colour theme.</param>
/// <param name="ProjectView">Tiles or a list on the Projects page.</param>
/// <param name="WidgetPanel">Whether the editor's widget panel floats or is docked (R1.26, R1.30).</param>
/// <param name="EditorView">The editor's Designer or Expert view (R1.50).</param>
/// <param name="RememberChats">Memory (R2.7, P12): whether the Chat tab's conversations are remembered; off by default.</param>
public sealed record PreferencesDto(
    ThemeMode Theme,
    ListView ProjectView,
    WidgetPanelMode WidgetPanel = WidgetPanelMode.Floating,
    EditorView EditorView = EditorView.Designer,
    bool RememberChats = false)
{
    /// <summary>A new user's preferences: the light theme, tiles, a floating widget panel, Designer view and no Memory.</summary>
    public static PreferencesDto Default { get; } = new(ThemeMode.Light, ListView.Tiles);
}
