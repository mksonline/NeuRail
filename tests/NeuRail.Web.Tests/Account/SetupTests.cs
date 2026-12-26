using System.Net;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Account;

/// <summary>First-run setup (R1.6): only while no account exists, with the password rules, and closed afterwards.</summary>
public sealed class SetupTests : IAsyncLifetime
{
    private const string Email = "admin@neurail.test";
    private const string Password = "correct horse battery";
    private readonly NeuRailAppFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData("/")]
    [InlineData("/projects")]
    [InlineData("/account/login")]
    public async Task Page_BeforeSetup_RedirectsToSetup(string path)
    {
        var response = await _factory.CreateClient().GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/setup", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Healthz_BeforeSetup_IsServed()
    {
        var response = await _factory.CreateClient().GetAsync(new Uri("/healthz", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Setup_WeakPassword_ShowsTheRuleAndCreatesNoAccount()
    {
        var client = _factory.CreateClient();

        var response = await PostSetupAsync(client, "short", "short");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("at least 12 characters", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(db => db.Users));
        Assert.Equal(0, await CountAsync(db => db.Workspaces));
    }

    [Fact]
    public async Task Setup_OversizedPassword_IsRefused()
    {
        var password = new string('p', 257);

        var response = await PostSetupAsync(_factory.CreateClient(), password, password);

        Assert.Contains("The password is too long.", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(db => db.Users));
    }

    [Fact]
    public async Task Setup_PasswordsDiffer_ShowsTheProblem()
    {
        var response = await PostSetupAsync(_factory.CreateClient(), Password, Password + "!");

        Assert.Contains("The passwords don&#x27;t match.", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(db => db.Users));
    }

    [Fact]
    public async Task Setup_Valid_CreatesAdminWorkspaceAndEchoThenSignsIn()
    {
        var client = _factory.CreateClient();

        var response = await PostSetupAsync(client, Password, Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("Flowchemy.Auth=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var user = await db.Users.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(Email, user.Email);

        // Nothing has proven the address yet; codes go to it only once the admin confirms it from Profile (DEC-037).
        Assert.False(user.EmailConfirmed);
        Assert.True(await db.Workspaces.AnyAsync(workspace => workspace.Id == user.WorkspaceId, TestContext.Current.CancellationToken));
        Assert.True(await db.Assistants.IgnoreQueryFilters().AnyAsync(row => row.WorkspaceId == user.WorkspaceId && row.Provider == "echo" && row.Name == "Echo", TestContext.Current.CancellationToken));
        Assert.True(await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == AuditEventTypes.SetupCompleted, TestContext.Current.CancellationToken));

        var projects = await client.GetAsync(new Uri("/api/v1/projects", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, projects.StatusCode);
    }

    [Theory]
    [InlineData("/setup")]
    [InlineData("/setup/")]
    [InlineData("/SETUP")]
    [InlineData("/Setup//")]
    public async Task Setup_AfterAnAccountExists_IsNotFound(string path)
    {
        await _factory.AddUserAsync("someone@neurail.test", Password);

        var response = await _factory.CreateClient().GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Setup_SecondPostAfterSetup_IsNotFound()
    {
        var first = _factory.CreateClient();
        var token = await NeuRailAppFactory.AntiforgeryTokenAsync(first, "/setup");
        await PostSetupAsync(_factory.CreateClient(), Password, Password);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "setup",
            ["__RequestVerificationToken"] = token,
            ["Input.Email"] = "intruder@neurail.test",
            ["Input.Password"] = Password,
            ["Input.ConfirmPassword"] = Password,
        });
        var response = await first.PostAsync(new Uri("/setup", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, await CountAsync(db => db.Users));
    }

    private static Task<HttpResponseMessage> PostSetupAsync(HttpClient client, string password, string confirm) =>
        NeuRailAppFactory.PostFormAsync(client, "/setup", "setup", new()
        {
            ["Input.Email"] = Email,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = confirm,
        });

    private async Task<int> CountAsync<T>(Func<NeuRailDbContext, IQueryable<T>> rows)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await rows(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>()).CountAsync(TestContext.Current.CancellationToken);
    }
}
