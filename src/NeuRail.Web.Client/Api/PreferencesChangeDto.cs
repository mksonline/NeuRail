using System.Text.Json.Serialization;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// A change to the signed-in user's preferences: only the values given change, and the server merges them into the
/// stored preferences, so a tab or device with an older copy can't undo a change it didn't make (DEC-028).
/// </summary>
/// <param name="Theme">The new theme, or <see langword="null"/> to keep it.</param>
/// <param name="ProjectView">The new Projects view, or <see langword="null"/> to keep it.</param>
/// <param name="WidgetPanel">The new widget panel mode, or <see langword="null"/> to keep it.</param>
/// <param name="EditorView">The new editor view, or <see langword="null"/> to keep it.</param>
/// <param name="RememberChats">Whether to remember chats (R2.7), or <see langword="null"/> to keep it.</param>
public sealed record PreferencesChangeDto(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ThemeMode? Theme = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ListView? ProjectView = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WidgetPanelMode? WidgetPanel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EditorView? EditorView = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RememberChats = null)
{
    /// <summary>Applies the change to a set of preferences.</summary>
    /// <param name="preferences">The preferences before the change.</param>
    /// <returns>The preferences with the given values replaced.</returns>
    public PreferencesDto ApplyTo(PreferencesDto preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return new(
            Theme ?? preferences.Theme,
            ProjectView ?? preferences.ProjectView,
            WidgetPanel ?? preferences.WidgetPanel,
            EditorView ?? preferences.EditorView,
            RememberChats ?? preferences.RememberChats);
    }
}
