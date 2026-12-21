using System.Net;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Account;

/// <summary>
/// Forgot password? (R1.45): the same answer whether or not an account matches, codes only to a confirmed email, one
/// message for every failed reset, and sign-in with the email or the username (owner decision Q17).
/// </summary>
public sealed class ForgotPasswordTests : IAsyncLifetime
{
    private const string Email = "ada@neurail.test";
    private const string Password = "correct horse battery";
    private const string NewPassword = "a brand new passphrase";
    private const string Page = "/account/forgot-password";
    private readonly NeuRailAppFactory _factory = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The app shows its setup page until an account exists; this one never matches the tests' names.
    public async ValueTask InitializeAsync() => await _factory.AddUserAsync("owner@neurail.test", Password, userName: "owner");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Page_ServerWithoutMail_SaysHowToSetItUp()
    {
        _factory.Mail.IsAvailable = false;

        var html = await _factory.CreateClient().GetStringAsync(new Uri(Page, UriKind.Relative), Ct);

        Assert.Contains("id=\"no-mail\"", html, StringComparison.Ordinal);
        Assert.Contains("set up email (README", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SignInPage_LinksToIt()
    {
        var html = await _factory.CreateClient().GetStringAsync(new Uri("/account/login", UriKind.Relative), Ct);

        Assert.Contains("href=\"account/forgot-password\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_KnownAndUnknownAccounts_GetTheSameAnswerAndOnlyTheKnownOneAnEmail()
    {
        await _factory.AddUserAsync(Email, Password, userName: "ada", emailConfirmed: true);

        var known = await RequestAsync("ada");
        var unknown = await RequestAsync("nobody@neurail.test");

        Assert.Equal(Sentence(known), Sentence(unknown));
        await WaitForAuditAsync(AuditEventTypes.PasswordResetRequested, "unknown account");
        var mail = Assert.Single(_factory.Mail.Sent);
        Assert.Equal((Email, "Your NeuRail password reset code"), (mail.To, mail.Subject));
    }

    [Fact]
    public async Task Request_EmailNotConfirmed_SendsNothing()
    {
        await _factory.AddUserAsync(Email, Password);

        await RequestAsync(Email);

        await WaitForAuditAsync(AuditEventTypes.PasswordResetRequested, Email);
        Assert.Empty(_factory.Mail.Sent);
    }

    [Fact]
    public async Task Reset_WithTheCode_LeadsToSignInWithTheNewPassword()
    {
        await _factory.AddUserAsync(Email, Password, userName: "ada", emailConfirmed: true);
        await RequestAsync(Email);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;

        var reset = await ResetAsync(Email, code, NewPassword, NewPassword);

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal("/account/login?reset=1", reset.Headers.Location?.AbsolutePath + reset.Headers.Location?.Query);
        Assert.Contains("id=\"reset-done\"", await _factory.CreateClient().GetStringAsync(new Uri("/account/login?reset=1", UriKind.Relative), Ct), StringComparison.Ordinal);
        await _factory.SignInAsync("ada", NewPassword);
        await _factory.Mail.WaitForAsync(sent => sent.Subject == "Your NeuRail password changed");
    }

    [Fact]
    public async Task Reset_WrongCodes_SameMessageEveryTime_AndTheFifthLocksTheAccount()
    {
        await _factory.AddUserAsync(Email, Password, emailConfirmed: true);
        await RequestAsync(Email);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;
        var wrong = code == "000000" ? "000001" : "000000";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var response = await ResetAsync(Email, wrong, NewPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("the code is wrong or has expired", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var right = await ResetAsync(Email, code, NewPassword, NewPassword);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Contains("the code is wrong or has expired", await right.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reset_UnknownAccount_SameMessage()
    {
        var response = await ResetAsync("nobody@neurail.test", "123456", NewPassword, NewPassword);

        Assert.Contains("the code is wrong or has expired", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reset_Refused_TheTypedPasswordAndCodeDontComeBackInThePage()
    {
        var refused = await ResetAsync(Email, "135791", NewPassword, NewPassword);
        var invalid = await ResetAsync(Email, "135791", NewPassword, "another passphrase");

        foreach (var html in new[] { await refused.Content.ReadAsStringAsync(Ct), await invalid.Content.ReadAsStringAsync(Ct) })
        {
            Assert.DoesNotContain(NewPassword, html, StringComparison.Ordinal);
            Assert.DoesNotContain("another passphrase", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("135791", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("short", "short", "Use 12 characters or more.")]
    [InlineData(NewPassword, "another passphrase", "The new passwords don")]
    public async Task Reset_BadNewPassword_SaysWhy(string newPassword, string confirmation, string message)
    {
        var response = await ResetAsync(Email, "123456", newPassword, confirmation);

        Assert.Contains(message, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendAgain_SendsAnotherCodeAfterAMinute_AndSaysTheSameAtOnce()
    {
        await _factory.AddUserAsync(Email, Password, emailConfirmed: true);
        await RequestAsync(Email);
        await _factory.Mail.WaitForAsync(sent => sent.To == Email);

        var again = await NeuRailAppFactory.PostFormAsync(_factory.CreateClient(), Page, "resend", new() { ["Resend.Identifier"] = Email });

        Assert.Contains("id=\"sent\"", await again.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await WaitForAuditCountAsync(AuditEventTypes.PasswordResetRequested, 2);
        Assert.Single(_factory.Mail.Sent);
    }

    [Fact]
    public async Task SignIn_WithTheUsername_Works() =>
        await (await AddAndSignInAsync("ada")).GetAsync(new Uri("api/v1/account", UriKind.Relative), Ct);

    [Fact]
    public async Task SignIn_UnknownName_IsAuditedWithoutWhatWasTyped()
    {
        var response = await NeuRailAppFactory.PostFormAsync(
            _factory.CreateClient(), "/account/login", "login", new() { ["Input.Identifier"] = "my secret passphrase", ["Input.Password"] = Password });

        Assert.Contains("Wrong email, username or password.", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await using var scope = _factory.Services.CreateAsyncScope();
        var subjects = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Select(row => row.Subject).ToListAsync(Ct);
        Assert.Equal(["unknown account"], subjects);
    }

    private async Task<HttpClient> AddAndSignInAsync(string userName)
    {
        await _factory.AddUserAsync(Email, Password, userName: userName);
        return await _factory.SignInAsync(userName, Password);
    }

    private async Task<string> RequestAsync(string identifier)
    {
        var response = await NeuRailAppFactory.PostFormAsync(_factory.CreateClient(), Page, "forgot", new() { ["Request.Identifier"] = identifier });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private Task<HttpResponseMessage> ResetAsync(string identifier, string code, string newPassword, string confirmation) =>
        NeuRailAppFactory.PostFormAsync(_factory.CreateClient(), Page, "reset", new()
        {
            ["Reset.Identifier"] = identifier,
            ["Reset.Code"] = code,
            ["Reset.NewPassword"] = newPassword,
            ["Reset.ConfirmPassword"] = confirmation,
        });

    // The page's message, without the form fields and tokens that differ between requests.
    private static string Sentence(string html)
    {
        var start = html.IndexOf("<p id=\"sent\">", StringComparison.Ordinal);
        Assert.True(start >= 0, "The page doesn't say a code was sent.");
        return html[start..html.IndexOf("</p>", start, StringComparison.Ordinal)];
    }

    private async Task WaitForAuditAsync(string type, string subject)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == type && row.Subject == subject, Ct))
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail($"No {type} audit entry for {subject}.");
    }

    private async Task WaitForAuditCountAsync(string type, int count)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().CountAsync(row => row.Type == type, Ct) >= count)
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail($"Fewer than {count} {type} audit entries.");
    }
}
