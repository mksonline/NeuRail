using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>Reading stored preferences (DEC-028): a document the app can't use gives the defaults instead of an error.</summary>
public sealed class UserPreferencesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"theme\":\"dark\",\"projectView\":7}")]
    [InlineData("{\"theme\":3,\"projectView\":\"list\"}")]
    public void Read_UnusableDocument_GivesTheDefaults(string? json)
    {
        Assert.Equal(PreferencesDto.Default, UserPreferences.Read(json));
    }

    [Fact]
    public void Read_StoredDocument_GivesItsValues()
    {
        Assert.Equal(
            new PreferencesDto(ThemeMode.Dark, ListView.List),
            UserPreferences.Read("{\"theme\":\"dark\",\"projectView\":\"list\"}"));
    }

    [Fact]
    public void Read_DocumentFromAnOlderVersion_IgnoresWhatItNoLongerKnows()
    {
        // Before Q12 the preferences also kept a page size; documents stored then may still have it.
        Assert.Equal(
            new PreferencesDto(ThemeMode.Dark, ListView.List),
            UserPreferences.Read("{\"theme\":\"dark\",\"projectView\":\"list\",\"projectPageSize\":12}"));
    }

    [Fact]
    public void Read_EditorChoices_GivesThemAndOlderDocumentsGetTheirDefaults()
    {
        Assert.Equal(
            new PreferencesDto(ThemeMode.Light, ListView.Tiles, WidgetPanelMode.Docked, EditorView.Expert),
            UserPreferences.Read("{\"theme\":\"light\",\"projectView\":\"tiles\",\"widgetPanel\":\"docked\",\"editorView\":\"expert\"}"));
        Assert.Equal(
            new PreferencesDto(ThemeMode.Dark, ListView.List, WidgetPanelMode.Floating, EditorView.Designer),
            UserPreferences.Read("{\"theme\":\"dark\",\"projectView\":\"list\"}"));
    }

    [Fact]
    public void Problems_UndefinedEditorChoices_NameEachField()
    {
        var problems = UserPreferences.Problems(PreferencesDto.Default with { WidgetPanel = (WidgetPanelMode)7, EditorView = (EditorView)9 });

        Assert.Equal(["widgetPanel", "editorView"], problems.Keys);
    }

    [Fact]
    public void Problems_Defaults_AreNone()
    {
        Assert.Empty(UserPreferences.Problems(PreferencesDto.Default));
    }

    [Fact]
    public void Problems_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => UserPreferences.Problems(null!));
    }
}
