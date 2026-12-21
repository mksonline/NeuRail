using System.Net;
using System.Net.Http.Json;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>Pinned sample data (R3.24, DEC-091): kept per workflow, masked, workspace-scoped, never exported, used only when asked.</summary>
public sealed class PinApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = default!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Pins => $"api/v1/projects/{_projectId}/workflows/main/pins";

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Pins");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Put_Text_KeepsItMaskedAndListsIt()
    {
        var response = await _client.PutAsJsonAsync($"{Pins}/llm/response", new PinInputDto("text", "Hello, key sk-proj-abcdefghijklmnopqrstuvwxyz0123456789"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listed = Assert.Single((await _client.GetFromJsonAsync<List<PinDto>>(Pins, Ct))!);
        Assert.Equal(("llm", "response", "text"), (listed.WidgetId, listed.PortId, listed.DataType));
        Assert.DoesNotContain("sk-proj-abcdefghijklmnopqrstuvwxyz0123456789", listed.Preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Put_TableAsCsv_KeepsItsRowsAndColumns()
    {
        var response = await _client.PutAsJsonAsync($"{Pins}/data/table", new PinInputDto("table", "name,age\nAda,36\nAlan,41"), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("2 rows: name, age", (await response.Content.ReadFromJsonAsync<PinDto>(Ct))!.Preview);
    }

    [Fact]
    public async Task Put_OtherDataTypeOrTooLarge_Is400()
    {
        var chart = await _client.PutAsJsonAsync($"{Pins}/c/chart", new PinInputDto("chart", "{}"), Ct);
        var large = await _client.PutAsJsonAsync($"{Pins}/a/text", new PinInputDto("text", new string('x', (256 * 1024) + 1)), Ct);

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (chart.StatusCode, large.StatusCode));
    }

    [Fact]
    public async Task Put_MoreThanTheLimit_Is400()
    {
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"{Pins}/w{i}/text", new PinInputDto("text", "x"), Ct)).StatusCode);
        }

        var response = await _client.PutAsJsonAsync($"{Pins}/w20/text", new PinInputDto("text", "x"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"{Pins}/w0/text", new PinInputDto("text", "replaced"), Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_Pin_RemovesItThenIs404()
    {
        await _client.PutAsJsonAsync($"{Pins}/a/text", new PinInputDto("text", "x"), Ct);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Pins}/a/text", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"{Pins}/a/text", Ct)).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<List<PinDto>>(Pins, Ct))!);
    }

    [Fact]
    public async Task Pins_OfAnotherWorkspace_Are404()
    {
        await _client.PutAsJsonAsync($"{Pins}/a/text", new PinInputDto("text", "secret sample"), Ct);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Pins, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"{Pins}/a/text", new PinInputDto("text", "x"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Pins}/a/text", Ct)).StatusCode);
        Assert.Equal("secret sample", Assert.Single((await _client.GetFromJsonAsync<List<PinDto>>(Pins, Ct))!).Preview);
    }

    [Fact]
    public async Task Export_ProjectWithPins_HoldsNoPin()
    {
        await _client.PutAsJsonAsync($"{Pins}/a/text", new PinInputDto("text", "pinned-sample-value"), Ct);

        var export = await _client.GetStringAsync($"api/v1/projects/{_projectId}/export", Ct);

        Assert.DoesNotContain("pinned-sample-value", export, StringComparison.Ordinal);
    }
}
