using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests;

/// <summary>The preferences in the browser (DEC-028): taken once from the server's page, then changed and saved.</summary>
public sealed class UserPreferencesStateTests
{
    private static readonly PreferencesDto Dark = PreferencesDto.Default with { Theme = ThemeMode.Dark };

    private readonly FakeNeuRailApi _api = new();

    [Fact]
    public void Current_New_IsTheDefaults()
    {
        Assert.Equal(PreferencesDto.Default, new UserPreferencesState(_api).Current);
        Assert.Equal(new PreferencesDto(ThemeMode.Light, ListView.Tiles), PreferencesDto.Default);
    }

    [Fact]
    public void Initialize_Null_KeepsTheDefaults()
    {
        var state = new UserPreferencesState(_api);

        state.Initialize(null);
        state.Initialize(Dark);

        Assert.Equal(Dark, state.Current);
    }

    [Fact]
    public void Initialize_Twice_KeepsTheFirst()
    {
        var state = new UserPreferencesState(_api);

        state.Initialize(Dark);
        state.Initialize(PreferencesDto.Default);

        Assert.Equal(Dark, state.Current);
    }

    [Fact]
    public async Task SaveAsync_Change_ShowsAtOnceTellsListenersAndSendsOnlyTheChange()
    {
        var state = new UserPreferencesState(_api);
        state.Initialize(PreferencesDto.Default with { ProjectView = ListView.List });
        var seen = new List<PreferencesDto>();
        state.Changed += () => seen.Add(state.Current);
        var change = new PreferencesChangeDto(Theme: ThemeMode.Dark);

        await state.SaveAsync(change, TestContext.Current.CancellationToken);

        Assert.Equal([new PreferencesDto(ThemeMode.Dark, ListView.List)], seen);
        Assert.Equal([change], _api.SavedPreferences);
    }

    [Fact]
    public async Task SaveAsync_BeforeInitialize_WinsOverTheServersCopy()
    {
        var state = new UserPreferencesState(_api);

        await state.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), TestContext.Current.CancellationToken);
        state.Initialize(PreferencesDto.Default);

        Assert.Equal(Dark, state.Current);
    }

    [Fact]
    public async Task SaveAsync_ServerFails_KeepsTheChangeAndThrows()
    {
        _api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("No.", 500));
        var state = new UserPreferencesState(_api);

        await Assert.ThrowsAsync<ApiException>(() => state.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), TestContext.Current.CancellationToken));

        Assert.Equal(Dark, state.Current);
    }

    [Fact]
    public async Task SaveAsync_Null_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => new UserPreferencesState(_api).SaveAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ApplyTo_EmptyChange_KeepsEverything()
    {
        Assert.Equal(Dark, new PreferencesChangeDto().ApplyTo(Dark));
    }

    [Fact]
    public void ApplyTo_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new PreferencesChangeDto().ApplyTo(null!));
    }
}
