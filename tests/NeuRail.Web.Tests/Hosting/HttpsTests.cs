using System.Net;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// HTTPS in every environment (owner decision Q9, DEC-027): plain HTTP only redirects, cookies are Secure even in
/// Development, and HSTS is sent outside Development only.
/// </summary>
public sealed class HttpsTests
{
    private const string Password = "correct horse battery";

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Request_PlainHttp_RedirectsToHttps(string environment)
    {
        await using var factory = new NeuRailAppFactory { EnvironmentName = environment };
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost/"), AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri("/projects?view=all", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal($"https://localhost:{NeuRailAppFactory.HttpsPort}/projects?view=all", response.Headers.Location?.AbsoluteUri);
    }

    [Fact]
    public async Task Cookies_Development_AreStillSecure()
    {
        await using var factory = new NeuRailAppFactory { EnvironmentName = "Development" };
        await factory.AddUserAsync("ada@neurail.test", Password);
        var client = factory.CreateClient();
        var page = await client.GetAsync(new Uri("/account/login", UriKind.Relative), TestContext.Current.CancellationToken);

        var response = await NeuRailAppFactory.PostFormAsync(
            client, "/account/login", "login", new() { ["Input.Identifier"] = "ada@neurail.test", ["Input.Password"] = Password });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var antiforgery = Assert.Single(page.Headers.GetValues("Set-Cookie"), value => value.StartsWith(".AspNetCore.Antiforgery.", StringComparison.Ordinal));
        var auth = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("Flowchemy.Auth=", StringComparison.Ordinal));
        Assert.Contains("secure", antiforgery, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", auth, StringComparison.OrdinalIgnoreCase);

        // Over HTTPS, the old "same as request" rule marks cookies Secure too, so the configured policy is checked as well.
        var authOptions = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
        var antiforgeryOptions = factory.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value;
        Assert.Equal((CookieSecurePolicy.Always, CookieSecurePolicy.Always), (authOptions.Cookie.SecurePolicy, antiforgeryOptions.Cookie.SecurePolicy));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public async Task Response_HostName_SendsHstsOutsideDevelopmentOnly(string environment, bool expected)
    {
        await using var factory = new NeuRailAppFactory { EnvironmentName = environment };

        // Browsers never get HSTS for localhost, so the request uses a real host name.
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://flowchemy.example/"), AllowAutoRedirect = false });
        var response = await client.GetAsync(new Uri("/healthz", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
    }
}
