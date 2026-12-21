using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Tools;

/// <summary>HTTP Request (R1.51): calls an address through the host's guarded HTTP service.</summary>
public sealed class HttpRequestWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Get_SendsTheAuthorizationAndHeadersAndReturnsTheBody()
    {
        var http = new FakeHttp(new WidgetHttpResponse(200, "[\"gpt\"]", "application/json"));
        var harness = Harness(http, w =>
        {
            w.Url = " https://api.example.com/v1/models ";
            w.Authorization = "Bearer abc";
            w.Headers = new() { ["Accept"] = "application/json" };
            w.Body = "ignored for GET";
        });

        await harness.RunAsync(Token);

        Assert.Equal("[\"gpt\"]", harness.Output(w => w.Response));
        var request = Assert.Single(http.Requests);
        Assert.Equal(("GET", "https://api.example.com/v1/models", null), (request.Method, request.Url.ToString(), request.Body));
        Assert.Equal("Bearer abc", request.Headers["Authorization"]);
        Assert.Equal("application/json", request.Headers["Accept"]);
        Assert.DoesNotContain("abc", request.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_PostWithALinkedBody_SendsTheLinkedText()
    {
        var http = new FakeHttp(new WidgetHttpResponse(201, "created", "text/plain"));
        var harness = Harness(http, w =>
        {
            w.Url = "https://api.example.com/items";
            w.Method = HttpMethodChoice.Post;
            w.Body = "the property's body";
        }).WithInput(w => w.BodyInput, "{\"name\":\"linked\"}");

        await harness.RunAsync(Token);

        Assert.Equal(("POST", "{\"name\":\"linked\"}"), (http.Requests[0].Method, http.Requests[0].Body));
    }

    [Theory]
    [InlineData("ftp://files.example.com", "isn't a web address")]
    [InlineData("not a url", "isn't a web address")]
    public async Task Execute_NotAWebAddress_Fails(string url, string message)
    {
        var http = new FakeHttp(new WidgetHttpResponse(200, "", null));
        var harness = Harness(http, w => w.Url = url);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(401, "Check the key")]
    [InlineData(403, "Check the key")]
    [InlineData(500, "Check the URL")]
    public async Task Execute_ErrorStatus_FailsWithTheStatus(int status, string recommendation)
    {
        var harness = Harness(new FakeHttp(new WidgetHttpResponse(status, "nope", null)), w => w.Url = "https://api.example.com/x");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal($"api.example.com answered {status}.", exception.Message);
        Assert.StartsWith(recommendation, exception.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Descriptor_Authorization_SendsToTheUrlsHost()
    {
        var descriptor = WidgetDescriptor.Create<HttpRequestWidget>();

        var authorization = descriptor.Properties.Single(property => property.Id == "authorization");
        Assert.Equal((true, "url"), (authorization.SendsToServer, authorization.TargetHostProperty));
        Assert.Equal(["url", "method", "authorization", "headers", "body"], descriptor.Properties.Select(property => property.Id));
    }

    [Fact]
    public void Widget_WithEverySetting_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<HttpRequestWidget>(w =>
        {
            w.Url = "https://api.example.com";
            w.Method = HttpMethodChoice.Patch;
            w.Authorization = "Bearer $api:Key";
            w.Headers = new() { ["X-A"] = "1" };
            w.Body = "{}";
        });

    private static WidgetTestHarness<HttpRequestWidget> Harness(FakeHttp http, Action<HttpRequestWidget> configure) =>
        new(configure, services => services.AddSingleton<IWidgetHttp>(http));

    private sealed class FakeHttp(WidgetHttpResponse response) : IWidgetHttp
    {
        public List<WidgetHttpRequest> Requests { get; } = [];

        public Task<WidgetHttpResponse> SendAsync(WidgetHttpRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(response);
        }
    }
}
