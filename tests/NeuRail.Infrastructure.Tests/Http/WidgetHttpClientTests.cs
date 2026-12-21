using System.Net;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Http;
using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Http;

/// <summary>The HTTP service widgets use (R1.51): guarded addresses, no header splitting, bounded responses.</summary>
public sealed class WidgetHttpClientTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SendAsync_Request_SendsMethodHeadersAndBody()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("done") });
        var client = Client(handler);

        var response = await client.SendAsync(
            new WidgetHttpRequest
            {
                Method = "POST",
                Url = new Uri("https://api.example.com/items"),
                Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer abc" },
                Body = "{\"a\":1}",
            },
            Token);

        Assert.Equal((201, "done", true), (response.StatusCode, response.Body, response.IsSuccess));
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("Bearer abc", handler.Request.Headers.Authorization!.ToString());
        Assert.Equal("application/json", handler.Request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("{\"a\":1}", handler.Body);
    }

    [Theory]
    [InlineData("Bearer abc\r\nX-Injected: 1")]
    [InlineData("Bearer abc\nX-Injected: 1")]
    [InlineData("abc\r")]
    public async Task SendAsync_HeaderValueWithALineBreak_IsRefusedBeforeSending(string value)
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(
            new WidgetHttpRequest { Url = new Uri("https://api.example.com"), Headers = new Dictionary<string, string> { ["Authorization"] = value } },
            Token));

        Assert.Contains("line break", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", exception.Message, StringComparison.Ordinal);
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData("Host")]
    [InlineData("host")]
    [InlineData(" HOST ")]
    [InlineData("Transfer-Encoding")]
    [InlineData("Connection")]
    [InlineData("Proxy-Authorization")]
    public async Task SendAsync_ConnectionHeader_IsRefusedBeforeSending(string name)
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(
            new WidgetHttpRequest
            {
                Url = new Uri("https://api.example.com"),
                Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer secret-value", [name] = "attacker.example" },
            },
            Token));

        Assert.Contains("can't be set by a widget", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-value", exception.Message, StringComparison.Ordinal);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SendAsync_HeaderNameWithALineBreak_IsRefused()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK));

        await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(
            new WidgetHttpRequest { Url = new Uri("https://api.example.com"), Headers = new Dictionary<string, string> { ["X-A\r\nX-B"] = "1" } },
            Token));

        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("https://user:pass@api.example.com")]
    public async Task SendAsync_BlockedAddress_IsRefused(string url)
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK));

        await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(new WidgetHttpRequest { Url = new Uri(url) }, Token));

        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task SendAsync_UnknownMethod_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => Client(new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK)))
            .SendAsync(new WidgetHttpRequest { Method = "TRACE", Url = new Uri("https://api.example.com") }, Token));

        Assert.Contains("TRACE", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_ResponseTooLong_Fails()
    {
        var handler = new RecordingHandler(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', WidgetHttpClient.MaxResponseCharacters + 1)) });

        var exception = await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(new WidgetHttpRequest { Url = new Uri("https://api.example.com") }, Token));

        Assert.Contains("longer than", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAsync_Unreachable_SaysWhichHost()
    {
        var handler = new RecordingHandler(null);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => Client(handler).SendAsync(new WidgetHttpRequest { Url = new Uri("https://down.example.com") }, Token));

        Assert.Equal("down.example.com couldn't be reached.", exception.Message);
    }

    [Fact]
    public void ToString_Request_LeavesOutTheHeaders()
    {
        var request = new WidgetHttpRequest { Url = new Uri("https://api.example.com"), Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer sk-secret" } };

        Assert.DoesNotContain("sk-secret", request.ToString(), StringComparison.Ordinal);
    }

    private static WidgetHttpClient Client(RecordingHandler handler) =>
        new(new Factory(handler), new OutboundRequestGuard(Options.Create(new NetworkOptions()), new FakeHostResolver([])));

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler(HttpResponseMessage? response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return response ?? throw new HttpRequestException("connection refused");
        }
    }
}
