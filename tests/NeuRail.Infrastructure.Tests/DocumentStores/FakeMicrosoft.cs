using System.Net;
using System.Text;
using NeuRail.Infrastructure.DocumentStores;

namespace NeuRail.Infrastructure.Tests.DocumentStores;

/// <summary>
/// An in-process stand-in for the Microsoft identity platform and Microsoft Graph: each request is recorded and answered
/// by <see cref="Respond"/>, so OneDrive tests never touch the network.
/// </summary>
internal sealed class FakeMicrosoft : HttpMessageHandler
{
    public const string Authority = "https://login.test/";
    public const string Graph = "https://graph.test/v1.0/";

    public List<(HttpMethod Method, string Uri, string? Body, string? Authorization)> Requests { get; } = [];

    /// <summary>Answers a request by its method and absolute address; the default is 404.</summary>
    public Func<HttpMethod, string, HttpResponseMessage> Respond { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);

    public static DocumentStoreOptions Options(long maxFileBytes = 64) => new()
    {
        MaxFileBytes = maxFileBytes,
        OneDrive = new OneDriveOptions
        {
            ClientId = "client-id",
            ClientSecret = "client-secret",
            AuthorityHost = new Uri(Authority),
            GraphBase = new Uri(Graph),
        },
    };

    public OneDriveClient Client(DocumentStoreOptions? options = null) => new(new HttpClient(this), Microsoft.Extensions.Options.Options.Create(options ?? Options()));

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Tokens(string access = "access-1", string refresh = "refresh-2", string scope = "Files.Read") =>
        Json($$"""{"access_token":"{{access}}","refresh_token":"{{refresh}}","scope":"{{scope}}","expires_in":3600}""");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.AbsoluteUri, body, request.Headers.Authorization?.ToString()));
        return Respond(request.Method, request.RequestUri.AbsoluteUri);
    }
}
