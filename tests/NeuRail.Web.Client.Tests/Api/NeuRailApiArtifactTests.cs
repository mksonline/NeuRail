using System.Net;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Api;

/// <summary>The API client's artifact and decision calls (DEC-093): paths, the token on writes, previews and refusals.</summary>
public sealed class NeuRailApiArtifactTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string ArtifactId = "33333333-3333-3333-3333-333333333333";
    private readonly RecordingHandler _handler = new();
    private readonly HttpClient _http;

    public NeuRailApiArtifactTests() => _http = new HttpClient(_handler) { BaseAddress = new Uri("https://neurail.test/") };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IEditorApi Api => new NeuRailApi(_http, new FakeAntiforgery("token-1"));

    [Theory]
    [InlineData(null, null, "/api/v1/projects/11111111-1111-1111-1111-111111111111/artifacts?workflowId=main")]
    [InlineData("extract 1", "run/2", "/api/v1/projects/11111111-1111-1111-1111-111111111111/artifacts?workflowId=main&widgetId=extract%201&runId=run%2F2")]
    public async Task GetArtifacts_Filters_AreSentInTheQuery(string? widgetId, string? runId, string path)
    {
        _handler.Respond = _ => RecordingHandler.Json(new ArtifactListDto([], [], new Dictionary<string, int> { ["extract"] = 2 }));

        var listing = await Api.GetArtifactsAsync(Id, "main", widgetId, runId, Token);

        Assert.Equal(path, Assert.Single(_handler.Requests).PathAndQuery);
        Assert.Equal(2, listing.Counts["extract"]);
    }

    [Fact]
    public async Task GetArtifact_NotFound_IsNull()
    {
        _handler.Respond = _ => RecordingHandler.Text("{\"status\":404}", HttpStatusCode.NotFound, "application/problem+json");

        Assert.Null(await Api.GetArtifactAsync(Id, ArtifactId, Token));
        Assert.Equal($"/api/v1/projects/{Id}/artifacts/{ArtifactId}", Assert.Single(_handler.Requests).PathAndQuery);
    }

    [Fact]
    public async Task GetArtifact_Found_IsRead()
    {
        var artifact = new ArtifactDto(ArtifactId, "reports/x/facts/a@1", "h", "inferences", "facts", "a", null, "application/json", 2, null, "main", "x", default, default, false, 0, null, null);
        _handler.Respond = _ => RecordingHandler.Json(new ArtifactDetailDto(artifact, "flowchemy.extract@1", [], []));

        Assert.Equal("flowchemy.extract@1", (await Api.GetArtifactAsync(Id, ArtifactId, Token))!.Producer);
    }

    [Theory]
    [InlineData("application/json", "{\"a\":1}")]
    [InlineData("text/plain", "hello")]
    public async Task GetArtifactContent_Text_IsReadAsText(string mediaType, string body)
    {
        _handler.Respond = _ => RecordingHandler.Text(body, HttpStatusCode.OK, mediaType);

        var content = await Api.GetArtifactContentAsync(Id, ArtifactId, Token);

        Assert.Equal((mediaType, body, null), (content.MediaType, content.Text, content.Bytes));
        Assert.Equal($"/api/v1/projects/{Id}/artifacts/{ArtifactId}/content", Assert.Single(_handler.Requests).PathAndQuery);
    }

    [Fact]
    public async Task GetArtifactContent_Image_IsReadAsBytes()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new("image/png") } } };

        var content = await Api.GetArtifactContentAsync(Id, ArtifactId, Token);

        Assert.Equal(("image/png", null), (content.MediaType, content.Text));
        Assert.Equal([1, 2, 3], content.Bytes);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task GetArtifactContent_Refused_IsAProblem(HttpStatusCode status)
    {
        _handler.Respond = _ => RecordingHandler.Text("{\"title\":\"Not previewed.\"}", status, "application/problem+json");

        var content = await Api.GetArtifactContentAsync(Id, ArtifactId, Token);

        Assert.Equal("Not previewed.", content.Problem);
        Assert.Null(content.Text);
    }

    [Fact]
    public async Task GetArtifactContent_ServerError_Throws()
    {
        _handler.Respond = _ => RecordingHandler.Text("{\"title\":\"Boom.\"}", HttpStatusCode.InternalServerError, "application/problem+json");

        await Assert.ThrowsAsync<ApiException>(() => Api.GetArtifactContentAsync(Id, ArtifactId, Token));
    }

    [Fact]
    public async Task PinAndDelete_SendTheirVerbsWithTheToken()
    {
        await Api.PinArtifactAsync(Id, ArtifactId, pinned: true, Token);
        await Api.DeleteArtifactAsync(Id, ArtifactId, Token);

        Assert.Equal(
            [("POST", $"/api/v1/projects/{Id}/artifacts/{ArtifactId}/pin", "token-1"), ("DELETE", $"/api/v1/projects/{Id}/artifacts/{ArtifactId}", "token-1")],
            _handler.Requests.Select(request => (request.Method.Method, request.PathAndQuery, request.AntiforgeryToken!)));
        Assert.Equal("{\"pinned\":true}", _handler.Requests[0].Body);
    }

    [Fact]
    public async Task GetDecisions_AsksForTheWorkflow()
    {
        _handler.Respond = _ => RecordingHandler.Json(new DecisionsDto([]));

        Assert.Empty((await Api.GetDecisionsAsync(Id, "main", Token)).Widgets);
        Assert.Equal($"/api/v1/projects/{Id}/decisions?workflowId=main", Assert.Single(_handler.Requests).PathAndQuery);
    }

    public void Dispose() => _http.Dispose();
}
