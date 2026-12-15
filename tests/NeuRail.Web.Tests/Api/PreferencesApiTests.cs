using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>The signed-in user's preferences (DEC-028): read, saved, checked and kept apart per user.</summary>
public sealed class PreferencesApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Get_NewUser_IsTheDefaultsWithReadableNames()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("api/v1/preferences", TestContext.Current.CancellationToken);

        Assert.Equal(
            ("light", "tiles", false),
            (json.GetProperty("theme").GetString(), json.GetProperty("projectView").GetString(), json.TryGetProperty("projectPageSize", out _)));
    }

    [Fact]
    public async Task Put_Valid_IsKeptForTheUser()
    {
        var ct = TestContext.Current.CancellationToken;
        var preferences = new PreferencesDto(ThemeMode.Dark, ListView.List);

        var response = await _client.PutAsJsonAsync("api/v1/preferences", preferences, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(preferences, await response.Content.ReadFromJsonAsync<PreferencesDto>(ct));
        Assert.Equal(preferences, await _client.GetFromJsonAsync<PreferencesDto>("api/v1/preferences", ct));
    }

    [Fact]
    public async Task Put_OneValue_KeepsTheOthersAsStored()
    {
        var ct = TestContext.Current.CancellationToken;
        await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(Theme: ThemeMode.Dark), ct);

        // A tab that still has the old theme changes only the view, so the theme set elsewhere stays.
        var response = await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(ProjectView: ListView.List), ct);

        var expected = new PreferencesDto(ThemeMode.Dark, ListView.List);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<PreferencesDto>(ct));
        Assert.Equal(expected, await _client.GetFromJsonAsync<PreferencesDto>("api/v1/preferences", ct));
    }

    [Fact]
    public async Task Put_EditorChoices_AreKeptWithTheOtherValues()
    {
        var ct = TestContext.Current.CancellationToken;
        await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(Theme: ThemeMode.Dark), ct);
        await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(WidgetPanel: WidgetPanelMode.Docked), ct);

        var response = await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesChangeDto(EditorView: EditorView.Expert), ct);

        var expected = new PreferencesDto(ThemeMode.Dark, ListView.Tiles, WidgetPanelMode.Docked, EditorView.Expert);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<PreferencesDto>(ct));
        Assert.Equal(expected, await _client.GetFromJsonAsync<PreferencesDto>("api/v1/preferences", ct));
        var json = await _client.GetStringAsync("api/v1/preferences", ct);
        Assert.Contains("\"widgetPanel\":\"docked\"", json, StringComparison.Ordinal);
        Assert.Contains("\"editorView\":\"expert\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Put_EditorValuesOutOfRange_Is400WithEachField()
    {
        using var content = new StringContent("{\"widgetPanel\":5,\"editorView\":9}", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PutAsync("api/v1/preferences", content, TestContext.Current.CancellationToken);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "widgetPanel");
        Assert.Equal("Choose the Designer or the Expert view.", errors.GetProperty("editorView")[0].GetString());
    }

    [Fact]
    public async Task Put_ValuesOutOfRange_Is400WithEachField()
    {
        using var content = new StringContent("{\"theme\":5,\"projectView\":9}", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PutAsync("api/v1/preferences", content, TestContext.Current.CancellationToken);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "theme");
        Assert.Equal("Show projects as tiles or as a list.", errors.GetProperty("projectView")[0].GetString());
    }

    [Fact]
    public async Task Put_UnknownName_Is400()
    {
        using var content = new StringContent("{\"theme\":\"blue\",\"projectView\":\"tiles\"}", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PutAsync("api/v1/preferences", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Preferences_OfAnotherUser_StayApart()
    {
        var ct = TestContext.Current.CancellationToken;
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        await _client.PutAsJsonAsync("api/v1/preferences", new PreferencesDto(ThemeMode.Dark, ListView.List), ct);

        Assert.Equal(PreferencesDto.Default, await other.GetFromJsonAsync<PreferencesDto>("api/v1/preferences", ct));
    }

    [Fact]
    public async Task Put_AccountDeleted_Is404()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
            Assert.True((await users.DeleteAsync((await users.FindByEmailAsync("ada@neurail.test"))!)).Succeeded);
        }

        var response = await _client.PutAsJsonAsync("api/v1/preferences", PreferencesDto.Default, ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Page_DarkPreference_IsRenderedDarkFromTheStart()
    {
        var ct = TestContext.Current.CancellationToken;
        var light = await _client.GetStringAsync(new Uri("/projects", UriKind.Relative), ct);
        await _client.PutAsJsonAsync("api/v1/preferences", PreferencesDto.Default with { Theme = ThemeMode.Dark }, ct);

        var dark = await _client.GetStringAsync(new Uri("/projects", UriKind.Relative), ct);

        Assert.Contains(DarkBackground, dark, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(DarkBackground, light, StringComparison.OrdinalIgnoreCase);
    }

    // The dark palette's background, as MudBlazor writes it into the page's theme styles.
    private const string DarkBackground = "--mud-palette-background: rgba(18,19,28,1)";
}
