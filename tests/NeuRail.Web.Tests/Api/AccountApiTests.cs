using System.Net;
using System.Net.Http.Json;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Mail;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The account API (owner decision Q17, R1.43, R1.44, R1.46): the profile, the email with its codes, the username and
/// the password. Every password or code check counts toward the lockout, a wrong one never answers 401, and a rejected
/// change leaves the account as it was.
/// </summary>
public sealed class AccountApiTests : IAsyncLifetime
{
    private const string Email = "ada@neurail.test";
    private const string Password = "correct horse battery";
    private const string NewPassword = "a brand new passphrase";
    private readonly NeuRailAppFactory _factory = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "api/v1/account" },
        { "PUT", "api/v1/account/profile" },
        { "POST", "api/v1/account/email/code" },
        { "POST", "api/v1/account/email" },
        { "PUT", "api/v1/account/email" },
        { "PUT", "api/v1/account/username" },
        { "PUT", "api/v1/account/password" },
        { "POST", "api/v1/account/password/code" },
        { "POST", "api/v1/account/password/reset" },
        { "POST", "api/v1/account/sign-out" },
    };

    public static TheoryData<ProfileInputDto, string> BadProfiles => new()
    {
        { new(new string('a', NeuRailUser.MaxFullNameLength + 1), null, null), "fullName" },
        { new(null, "call me", null), "phoneNumber" },
        { new(null, null, new DateOnly(1899, 12, 31)), "dateOfBirth" },
        { new(null, null, new DateOnly(3000, 1, 1)), "dateOfBirth" },
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Endpoint_SignedOut_Is401(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };

        var response = await _factory.CreateClient().SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Endpoint_WithoutTheAntiforgeryToken_ChangesNothing(string method, string path)
    {
        var client = await _factory.SignedInClientAsync(Email);
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(method == "GET" ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_AccountFromBeforeUsernames_HasNoUsernameAndAnUnconfirmedEmail()
    {
        var client = await _factory.SignedInClientAsync(Email);

        var account = await client.GetFromJsonAsync<AccountDto>("api/v1/account", Ct);

        Assert.Equal(new AccountDto(Email, false, Email, false, null, null, null, true), account);
    }

    [Fact]
    public async Task SaveProfile_Valid_SavesItWithoutSigningAnyoneOut()
    {
        var client = await _factory.SignedInClientAsync(Email);
        var stamp = (await UserAsync()).SecurityStamp;

        var response = await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto("  Ada Lovelace ", "+44 20 7946 0958", new DateOnly(1990, 12, 10)), Ct);

        var account = await ReadAsync<AccountDto>(response);
        Assert.Equal(("Ada Lovelace", "+44 20 7946 0958", new DateOnly(1990, 12, 10)), (account.FullName, account.PhoneNumber, account.DateOfBirth));
        Assert.Equal(stamp, (await UserAsync()).SecurityStamp);
        Assert.Equal([null], await AuditSubjectsAsync(AuditEventTypes.ProfileUpdated));
    }

    [Fact]
    public async Task SaveProfile_Empty_ClearsIt()
    {
        var client = await _factory.SignedInClientAsync(Email);
        await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto("Ada", "123456", new DateOnly(1990, 12, 10)), Ct);

        var account = await ReadAsync<AccountDto>(await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto(" ", "", null), Ct));

        Assert.Equal((null, null, null), (account.FullName, account.PhoneNumber, account.DateOfBirth));
    }

    [Theory]
    [MemberData(nameof(BadProfiles))]
    public async Task SaveProfile_Invalid_Is400ForThatField(ProfileInputDto input, string field)
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/profile", input, Ct), field);
    }

    [Fact]
    public async Task ConfirmEmail_WithTheCodeFromTheEmail_ConfirmsItAndKeepsTheCodeOutOfTheAuditLog()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await AssertNoContentAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct));
        var mail = await _factory.Mail.WaitForAsync(sent => sent.To == Email);
        var response = await client.PostAsJsonAsync("api/v1/account/email", new EmailChangeDto(Email, mail.Code[..3] + " " + mail.Code[3..]), Ct);

        Assert.Equal("Confirm your email for NeuRail", mail.Subject);
        Assert.True((await ReadAsync<AccountDto>(response)).EmailConfirmed);
        Assert.Equal(["EmailConfirmation"], await AuditSubjectsAsync(AuditEventTypes.AccountCodeSent));
        Assert.Single(await AuditSubjectsAsync(AuditEventTypes.EmailConfirmed));
        Assert.DoesNotContain(await AllAuditSubjectsAsync(), subject => subject?.Contains(mail.Code, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ConfirmEmail_AlreadyConfirmed_Is400()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct), "email");
    }

    [Fact]
    public async Task ConfirmEmail_WrongCode_Is400AndCountsTowardTheLockout()
    {
        var client = await _factory.SignedInClientAsync(Email);
        await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/email", new EmailChangeDto(Email, Wrong(code)), Ct), "code");

        Assert.Equal(1, (await UserAsync()).AccessFailedCount);
    }

    [Fact]
    public async Task Codes_FiveWrong_LockTheAccountEvenForTheRightCode()
    {
        var client = await _factory.SignedInClientAsync(Email);
        await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;

        HttpResponseMessage last = null!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            last = await client.PostAsJsonAsync("api/v1/account/email", new EmailChangeDto(Email, Wrong(code)), Ct);
        }

        Assert.Equal(HttpStatusCode.Locked, last.StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await client.PostAsJsonAsync("api/v1/account/email", new EmailChangeDto(Email, code), Ct)).StatusCode);
        var signIn = await NeuRailAppFactory.PostFormAsync(_factory.CreateClient(), "/account/login", "login", new() { ["Input.Identifier"] = Email, ["Input.Password"] = Password });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Contains("Wrong email, username or password.", await signIn.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangeEmail_WithoutThePassword_IsRefusedAndSendsNothing()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto("new@neurail.test"), Ct), "currentPassword");

        Assert.Empty(_factory.Mail.Sent);
    }

    [Fact]
    public async Task ChangeEmail_WithPasswordAndCode_MovesTheAccountAndTellsTheOldAddress()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        await AssertNoContentAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto("new@neurail.test", Password), Ct));
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == "new@neurail.test")).Code;
        var account = await ReadAsync<AccountDto>(await client.PostAsJsonAsync("api/v1/account/email", new EmailChangeDto("new@neurail.test", code), Ct));

        // An account that signs in with its email does so with the new one.
        Assert.Equal(("new@neurail.test", "new@neurail.test", true), (account.Email, account.UserName, account.EmailConfirmed));
        var notice = await _factory.Mail.WaitForAsync(sent => sent.To == Email && sent.Subject == "Your NeuRail email changed");
        Assert.Contains("n•••@neurail.test", notice.Body, StringComparison.Ordinal);
        Assert.Empty(notice.Code);
        await _factory.SignInAsync("new@neurail.test", Password);
    }

    [Fact]
    public async Task ChangeEmail_ToAnotherAccountsEmail_Is400()
    {
        await _factory.AddUserAsync("bob@neurail.test", Password);
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto("bob@neurail.test", Password), Ct), "email");
    }

    [Theory]
    [InlineData("\"Anyone\" <new@neurail.test>")]
    [InlineData("not an address")]
    public async Task EmailCode_NotABareAddress_Is400(string email)
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(email, Password), Ct), "email");
    }

    [Fact]
    public async Task EmailCode_AgainWithinAMinute_Is429()
    {
        var client = await _factory.SignedInClientAsync(Email);
        await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct);

        var again = await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, again.StatusCode);
        Assert.Single(_factory.Mail.Sent);
    }

    [Fact]
    public async Task EmailCode_MailServerFails_Is503WithoutDetails()
    {
        var client = await _factory.SignedInClientAsync(Email);
        _factory.Mail.Failure = new MailNotSentException("mail.internal refused the message", new InvalidOperationException());

        var response = await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("mail.internal", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerWithoutMail_CodesAre409_ButTheEmailCanBeCorrectedWithThePassword()
    {
        _factory.Mail.IsAvailable = false;
        var client = await _factory.SignedInClientAsync(Email);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("api/v1/account/email/code", new EmailCodeRequestDto(Email), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(new Uri("api/v1/account/password/code", UriKind.Relative), null, Ct)).StatusCode);
        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/email", new EmailSetDto("new@neurail.test", "wrong password"), Ct), "currentPassword");
        var account = await ReadAsync<AccountDto>(await client.PutAsJsonAsync("api/v1/account/email", new EmailSetDto("new@neurail.test", Password), Ct));

        Assert.Equal(("new@neurail.test", "new@neurail.test", false, false), (account.Email, account.UserName, account.EmailConfirmed, account.MailAvailable));
    }

    [Fact]
    public async Task SetEmail_ServerSendsMail_IsRefused()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/email", new EmailSetDto("new@neurail.test", Password), Ct), "email");
    }

    [Fact]
    public async Task ChangeUsername_Valid_SignsInWithItAndKeepsThisSession()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        var response = await client.PutAsJsonAsync("api/v1/account/username", new UserNameChangeDto("ada.l", Password), Ct);

        var account = await ReadAsync<AccountDto>(response);
        Assert.Equal(("ada.l", true), (account.UserName, account.HasUserName));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("Flowchemy.Auth=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto("Ada", null, null), Ct)).StatusCode);
        await _factory.SignInAsync("ada.l", Password);
        await _factory.SignInAsync(Email, Password);
        await _factory.Mail.WaitForAsync(sent => sent.To == Email && sent.Subject == "Your NeuRail username changed");
        Assert.Equal(["ada.l"], await AuditSubjectsAsync(AuditEventTypes.UserNameChanged));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("ada@neurail")]
    [InlineData("аda")]
    [InlineData("ada lovelace")]
    public async Task ChangeUsername_AgainstTheRule_Is400(string userName)
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/username", new UserNameChangeDto(userName, Password), Ct), "userName");
    }

    [Fact]
    public async Task ChangeUsername_Taken_Is400AndLeavesTheAccountAsItWas()
    {
        await _factory.AddUserAsync("bob@neurail.test", Password, userName: "bob");
        var client = await _factory.SignedInClientAsync(Email);
        var before = await UserAsync();

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/username", new UserNameChangeDto("BOB", Password), Ct), "userName");

        var after = await UserAsync();
        Assert.Equal((before.UserName, before.NormalizedUserName, before.SecurityStamp), (after.UserName, after.NormalizedUserName, after.SecurityStamp));
    }

    [Fact]
    public async Task ChangeUsername_WrongPassword_Is400AndCounts()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/username", new UserNameChangeDto("ada.l", "wrong password"), Ct), "currentPassword");

        Assert.Equal(1, (await UserAsync()).AccessFailedCount);
    }

    [Fact]
    public async Task ChangePassword_Valid_TheNewOneSignsInAndTheOwnerIsTold()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        await AssertNoContentAsync(await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto(Password, NewPassword), Ct));

        await _factory.SignInAsync(Email, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("api/v1/account", UriKind.Relative), Ct)).StatusCode);
        await _factory.Mail.WaitForAsync(sent => sent.Subject == "Your NeuRail password changed");
        Assert.Single(await AuditSubjectsAsync(AuditEventTypes.PasswordChanged));
    }

    [Fact]
    public async Task ChangePassword_TooShort_Is400()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto(Password, "short"), Ct), "newPassword");
    }

    [Fact]
    public async Task ChangePassword_FiveWrongCurrentPasswords_LockTheAccount()
    {
        var client = await _factory.SignedInClientAsync(Email);
        HttpResponseMessage last = null!;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            last = await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto("wrong password", NewPassword), Ct);
        }

        Assert.Equal(HttpStatusCode.Locked, last.StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto(Password, NewPassword), Ct)).StatusCode);
    }

    [Fact]
    public async Task PasswordCode_EmailNotConfirmed_Is400()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsync(new Uri("api/v1/account/password/code", UriKind.Relative), null, Ct), "email");
    }

    [Fact]
    public async Task PasswordCode_ThenReset_ChangesThePasswordOnce()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        await AssertNoContentAsync(await client.PostAsync(new Uri("api/v1/account/password/code", UriKind.Relative), null, Ct));
        var mail = await _factory.Mail.WaitForAsync(sent => sent.Subject == "Your NeuRail password reset code");
        await AssertNoContentAsync(await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(mail.Code, NewPassword), Ct));

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(mail.Code, "yet another passphrase"), Ct), "code");
        await _factory.SignInAsync(Email, NewPassword);
        Assert.Single(await AuditSubjectsAsync(AuditEventTypes.PasswordReset));
    }

    [Fact]
    public async Task PasswordReset_FiveWrongCodes_LockTheAccount()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);
        await client.PostAsync(new Uri("api/v1/account/password/code", UriKind.Relative), null, Ct);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;
        HttpResponseMessage last = null!;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            last = await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(Wrong(code), NewPassword), Ct);
        }

        Assert.Equal(HttpStatusCode.Locked, last.StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(code, NewPassword), Ct)).StatusCode);
    }

    [Fact]
    public async Task PasswordReset_TooShort_Is400()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);

        await ProjectApiTests.AssertProblemAsync(await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto("123456", "short"), Ct), "newPassword");
    }

    [Fact]
    public async Task SignOut_EndsTheSession()
    {
        var client = await _factory.SignedInClientAsync(Email);

        await AssertNoContentAsync(await client.PostAsync(new Uri("api/v1/account/sign-out", UriKind.Relative), null, Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri("api/v1/account", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task PasswordChange_SignsOtherSessionsOutWithinAMinute()
    {
        var time = new AdjustableTime(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        await using var factory = new NeuRailAppFactory { Time = time };
        var first = await factory.SignedInClientAsync(Email);
        var second = await factory.SignInAsync(Email, Password);

        await AssertNoContentAsync(await first.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto(Password, NewPassword), Ct));
        time.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(new Uri("api/v1/account", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync(new Uri("api/v1/account", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task PasswordReset_ManyWrongCodesAtOnce_EachCountsAndTheRightCodeNoLongerWorks()
    {
        var client = await _factory.SignedInClientAsync(Email, emailConfirmed: true);
        await client.PostAsync(new Uri("api/v1/account/password/code", UriKind.Relative), null, Ct);
        var code = (await _factory.Mail.WaitForAsync(sent => sent.To == Email)).Code;

        var guesses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(Wrong(code), NewPassword), Ct)));

        foreach (var guess in guesses)
        {
            // A wrong code or a lock, never an answer that tells the guesses apart.
            if (guess.StatusCode != HttpStatusCode.Locked)
            {
                await ProjectApiTests.AssertProblemAsync(guess, "code");
            }
        }

        Assert.NotEqual(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("api/v1/account/password/reset", new PasswordResetDto(code, NewPassword), Ct)).StatusCode);
    }

    [Fact]
    public async Task SetEmail_UsernameCantFollowTheNewAddress_MovesTheEmailAndKeepsTheUsername()
    {
        _factory.Mail.IsAvailable = false;
        var client = await _factory.SignedInClientAsync(Email);

        // Identity's usernames can't hold an apostrophe; email addresses can.
        var account = await ReadAsync<AccountDto>(await client.PutAsJsonAsync("api/v1/account/email", new EmailSetDto("o'brien@neurail.test", Password), Ct));

        Assert.Equal(("o'brien@neurail.test", Email), (account.Email, account.UserName));
        Assert.Single(await AuditSubjectsAsync(AuditEventTypes.EmailChanged));
        await _factory.SignInAsync("o'brien@neurail.test", Password);
    }

    [Fact]
    public async Task PasswordChecks_TooManyFromOneAddress_Are429()
    {
        // Three: signing in takes two requests from the sign-in limit, which is counted apart.
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3 };
        var client = await factory.SignedInClientAsync(Email);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto("wrong password", NewPassword), Ct), "currentPassword");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PutAsJsonAsync("api/v1/account/password", new PasswordChangeDto(Password, NewPassword), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto("Ada", null, null), Ct)).StatusCode);
    }

    [Fact]
    public async Task SaveProfile_DateOfBirth_AcceptsTodayAnywhereOnEarth()
    {
        // Ten past midnight UTC: it's already the 4th east of UTC, but nowhere the 5th.
        await using var factory = new NeuRailAppFactory { Time = new AdjustableTime(new DateTimeOffset(2026, 12, 3, 0, 10, 0, TimeSpan.Zero)) };
        var client = await factory.SignedInClientAsync(Email);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto(null, null, new DateOnly(2026, 12, 4)), Ct)).StatusCode);
        await ProjectApiTests.AssertProblemAsync(await client.PutAsJsonAsync("api/v1/account/profile", new ProfileInputDto(null, null, new DateOnly(2026, 12, 5)), Ct), "dateOfBirth");
    }

    private static string Wrong(string code) => code == "000000" ? "000001" : "000000";

    private static async Task AssertNoContentAsync(HttpResponseMessage response) =>
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<NeuRailUser> UserAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.AsNoTracking().SingleAsync(user => user.NormalizedEmail == "ADA@NEURAIL.TEST", Ct);
    }

    private async Task<List<string?>> AuditSubjectsAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(row => row.Type == type).Select(row => row.Subject).ToListAsync(Ct);
    }

    private async Task<List<string?>> AllAuditSubjectsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Select(row => row.Subject).ToListAsync(Ct);
    }
}
