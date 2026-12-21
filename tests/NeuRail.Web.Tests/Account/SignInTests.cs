using System.Net;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Account;

/// <summary>Sign-in, lockout and sign-out (R1.6), with the cookie flags and the audit trail.</summary>
public sealed class SignInTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private readonly NeuRailAppFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task SignIn_RightPassword_SetsAHardenedCookieAndRedirectsHome()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await SignInAsync(_factory.CreateClient(), "ada@neurail.test", Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.AbsolutePath);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("Flowchemy.Auth=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.True(await AuditedAsync(AuditEventTypes.SignInSucceeded));
    }

    [Theory]
    [InlineData("/projects", "/projects")]
    [InlineData("//evil.example", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    public async Task SignIn_ReturnUrl_StaysOnThisSite(string returnUrl, string expected)
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);
        var client = _factory.CreateClient();
        var page = "/account/login?ReturnUrl=" + Uri.EscapeDataString(returnUrl);

        var response = await NeuRailAppFactory.PostFormAsync(client, page, "login", new()
        {
            ["Input.Identifier"] = "ada@neurail.test",
            ["Input.Password"] = Password,
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        var (host, path) = location.IsAbsoluteUri ? (location.Host, location.AbsolutePath) : ("localhost", location.OriginalString);
        Assert.Equal("localhost", host);
        Assert.Equal(expected, path);
    }

    [Fact]
    public async Task SignIn_WrongPassword_ShowsOneMessageForEveryCause()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var wrongPassword = await SignInAsync(_factory.CreateClient(), "ada@neurail.test", "not the password");
        var unknownUser = await SignInAsync(_factory.CreateClient(), "nobody@neurail.test", Password);

        Assert.Equal(HttpStatusCode.OK, wrongPassword.StatusCode);
        Assert.Contains("Wrong email, username or password.", await wrongPassword.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Contains("Wrong email, username or password.", await unknownUser.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.True(await AuditedAsync(AuditEventTypes.SignInFailed));
    }

    [Fact]
    public async Task SignIn_WrongPassword_TheTypedPasswordDoesntComeBackInThePage()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await SignInAsync(_factory.CreateClient(), "ada@neurail.test", "not the password");

        Assert.DoesNotContain("not the password", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(257, 1, "The email or username is too long.")]
    [InlineData(1, 257, "The password is too long.")]
    public async Task SignIn_OversizedInput_IsRefusedBeforeSignInOrAudit(int emailExtra, int passwordLength, string message)
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await SignInAsync(_factory.CreateClient(), new string('a', emailExtra) + "@neurail.test", new string('p', passwordLength));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(message, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False(await AuditedAsync(AuditEventTypes.SignInFailed));
    }

    [Fact]
    public async Task SignIn_FiveWrongPasswords_LocksTheAccountEvenForTheRightOne_WithTheWrongPasswordAnswer()
    {
        var user = await _factory.AddUserAsync("ada@neurail.test", Password);
        var client = _factory.CreateClient();
        HttpResponseMessage last = null!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            last = await SignInAsync(client, "ada@neurail.test", "not the password");
        }

        var right = await SignInAsync(client, "ada@neurail.test", Password);
        var unknown = await SignInAsync(client, "nobody@neurail.test", Password);

        // A locked account answers like a wrong password, so the page doesn't tell that the account exists.
        foreach (var response in new[] { last, right, unknown })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Wrong email, username or password.", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        Assert.True(await AuditedAsync(AuditEventTypes.LockedOut));
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(user.Id))!));
    }

    [Fact]
    public async Task SignOut_WithToken_EndsTheSession()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>());
        var response = await client.PostAsync(new Uri("/account/logout", UriKind.Relative), content, TestContext.Current.CancellationToken);
        var api = await client.GetAsync(new Uri("/api/v1/projects", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith("/account/login", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
    }

    [Fact]
    public async Task SignOut_WithoutToken_IsRefused()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>());
        var response = await client.PostAsync(new Uri("/account/logout", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Page_SignedOut_RedirectsToSignIn()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await _factory.CreateClient().GetAsync(new Uri("/projects", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Page_SignedIn_PrerendersTheApp()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");

        var html = await client.GetStringAsync(new Uri("/projects", UriKind.Relative), TestContext.Current.CancellationToken);

        // Only a signed-in user gets the theme switch, so the server rendered the page with the sign-in state.
        Assert.Contains("Switch to the dark theme", html, StringComparison.Ordinal);
        Assert.Contains("_framework/blazor.web", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Root_SignedIn_RedirectsToTheProjectsPage()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");

        var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/projects", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Root_SignedOut_RedirectsToSignIn()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await _factory.CreateClient().GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task AccessDenied_IsAPlainPage()
    {
        await _factory.AddUserAsync("ada@neurail.test", Password);

        var response = await _factory.CreateClient().GetAsync(new Uri("/account/access-denied", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password) =>
        NeuRailAppFactory.PostFormAsync(client, "/account/login", "login", new() { ["Input.Identifier"] = email, ["Input.Password"] = password });

    private async Task<bool> AuditedAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == type, TestContext.Current.CancellationToken);
    }
}
