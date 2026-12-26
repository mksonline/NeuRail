using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tools;

/// <summary>
/// Calls a web address and returns the response (R1.51). The request goes through the host's guarded HTTP service
/// (<see cref="IWidgetHttp"/>). Authorization may hold an API key as <c>$api:Name</c>: the engine fills it in only
/// when the URL's host is one the key is bound to.
/// </summary>
[Widget("flowchemy.http-request", "HTTP Request", WidgetCategories.Steer, Icon = "Http", Keywords = "api, rest, web, url, fetch, call",
    Description = "Calls a web address, optionally with an API key, and returns the response as text.")]
public sealed class HttpRequestWidget : WidgetBase
{
    /// <summary>The body to send; when linked, it replaces <see cref="Body"/>.</summary>
    [Input("Body", Required = false)]
    public Input<string> BodyInput { get; } = new();

    /// <summary>The response body.</summary>
    [Output("Response")]
    public Output<string> Response { get; } = new();

    /// <summary>The address.</summary>
    [Property("URL", Required = true, Placeholder = "e.g. https://api.openai.com/v1/models")]
    public string Url { get; set; } = string.Empty;

    /// <summary>The method.</summary>
    [Property("Method")]
    public HttpMethodChoice Method { get; set; } = HttpMethodChoice.Get;

    /// <summary>The Authorization header, such as <c>Bearer $api:OpenAIKey</c>.</summary>
    [Property("Authorization", SendsToServer = true, TargetHostProperty = nameof(Url), Placeholder = "e.g. Bearer $api:OpenAIKey",
        Description = "Sent as the Authorization header. $api: keys are filled in only for hosts the key is bound to.")]
    public string? Authorization { get; set; }

    /// <summary>Other headers by name; they can't hold API keys.</summary>
    [Property("Headers", Group = PropertyGroup.Advanced)]
    public Dictionary<string, string> Headers { get; set; } = [];

    /// <summary>The body to send when nothing is linked to Body.</summary>
    [Property("Body", Editor = Editors.MultilineText, Group = PropertyGroup.Advanced)]
    public string? Body { get; set; }

    /// <inheritdoc />
    /// <remarks>Any method but GET writes, so it is sent on every run; a GET may be reused.</remarks>
    public override bool ActsOutsideRun => Method != HttpMethodChoice.Get;

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw new WidgetException("The URL isn't a web address.", "Write an address that starts with https://.");
        }

        var headers = new Dictionary<string, string>(Headers, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(Authorization))
        {
            headers["Authorization"] = Authorization.Trim();
        }

        var request = new WidgetHttpRequest
        {
            Method = Method.ToString().ToUpperInvariant(),
            Url = url,
            Headers = headers,
            Body = Method is HttpMethodChoice.Get or HttpMethodChoice.Delete ? null : context.Get(BodyInput) ?? Body,
        };
        var response = await context.Services.GetRequiredService<IWidgetHttp>().SendAsync(request, cancellationToken);
        if (!response.IsSuccess)
        {
            throw new WidgetException(
                $"{url.Host} answered {response.StatusCode}.",
                response.StatusCode is 401 or 403 ? "Check the key in Authorization and what it may do." : "Check the URL, the method and the body.");
        }

        context.Set(Response, response.Body);
    }
}

/// <summary>The methods HTTP Request can use.</summary>
public enum HttpMethodChoice
{
    /// <summary>GET: read, without a body.</summary>
    Get,

    /// <summary>POST: send a body.</summary>
    Post,

    /// <summary>PUT: replace with a body.</summary>
    Put,

    /// <summary>PATCH: change with a body.</summary>
    Patch,

    /// <summary>DELETE: remove, without a body.</summary>
    Delete,
}
