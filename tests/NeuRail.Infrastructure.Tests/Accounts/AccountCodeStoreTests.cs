using System.Text.RegularExpressions;
using NeuRail.Infrastructure.Accounts;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Accounts;

/// <summary>
/// Account codes (DEC-037): random, encrypted, valid for 10 minutes and once, burned after 5 wrong tries or a new
/// security stamp, and sent at most once a minute and five times an hour per account and purpose.
/// </summary>
public sealed partial class AccountCodeStoreTests : IAsyncLifetime
{
    private const string Stamp = "stamp-1";
    private TestHost _host = default!;
    private string _userId = string.Empty;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services
            .AddIdentityCore<NeuRailUser>(options =>
            {
                // NeuRail's password rule: length over composition (R1.6).
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Tokens.PasswordResetTokenProvider = EmailCodeTokenProvider.ProviderName;
                options.Tokens.ChangeEmailTokenProvider = EmailCodeTokenProvider.ProviderName;
                options.Tokens.EmailConfirmationTokenProvider = EmailCodeTokenProvider.ProviderName;
            })
            .AddEntityFrameworkStores<NeuRailDbContext>()
            .AddTokenProvider<EmailCodeTokenProvider>(EmailCodeTokenProvider.ProviderName));
        await using var scope = _host.CreateScope();
        var user = new NeuRailUser { UserName = "ada", Email = "ada@neurail.test", WorkspaceId = _host.WorkspaceId };
        Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>().CreateAsync(user, "correct horse battery")).Succeeded);
        _userId = user.Id;
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Issue_ThenVerify_AcceptsTheSixDigitCode()
    {
        var code = await IssueAsync();

        Assert.Matches(SixDigits(), code);
        Assert.True(await VerifyAsync(code));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("-")]
    public async Task Verify_CodeTypedInTwoGroups_AcceptsIt(string separator)
    {
        var code = await IssueAsync();

        Assert.True(await VerifyAsync(code[..3] + separator + code[3..]));
    }

    [Fact]
    public async Task Verify_WrongCode_FailsAndCountsATry()
    {
        var code = await IssueAsync();

        Assert.False(await VerifyAsync(Wrong(code)));

        Assert.Equal(1, (await RowAsync()).FailedAttempts);
        Assert.True(await VerifyAsync(code));
    }

    [Fact]
    public async Task Verify_FiveWrongTries_BurnTheCode()
    {
        var code = await IssueAsync();

        for (var attempt = 0; attempt < AccountCodeStore.MaxFailedAttempts; attempt++)
        {
            Assert.False(await VerifyAsync(Wrong(code)));
        }

        Assert.False(await VerifyAsync(code));
        Assert.Null((await RowAsync()).ProtectedCode);
    }

    [Fact]
    public async Task Verify_JustBeforeTenMinutes_StillWorks()
    {
        var code = await IssueAsync();

        _host.Time.Advance(AccountCodeStore.Lifetime);

        Assert.True(await VerifyAsync(code));
    }

    [Fact]
    public async Task Verify_AfterTenMinutes_Fails()
    {
        var code = await IssueAsync();

        _host.Time.Advance(AccountCodeStore.Lifetime + TimeSpan.FromSeconds(1));

        Assert.False(await VerifyAsync(code));
    }

    [Fact]
    public async Task Verify_SecurityStampChanged_Fails()
    {
        var code = await IssueAsync();

        Assert.False(await StoreAsync(store => store.VerifyAsync(_userId, AccountCodePurposes.ResetPassword, code, "stamp-2", Ct)));
    }

    [Fact]
    public async Task Verify_CodeForAnotherAddress_Fails()
    {
        var code = await StoreAsync(store => store.IssueAsync(_userId, "ChangeEmail:new@neurail.test", Stamp, Ct));

        Assert.False(await StoreAsync(store => store.VerifyAsync(_userId, "ChangeEmail:other@neurail.test", code, Stamp, Ct)));
        Assert.True(await StoreAsync(store => store.VerifyAsync(_userId, "ChangeEmail:new@neurail.test", code, Stamp, Ct)));
    }

    [Fact]
    public async Task Verify_NothingSent_Fails() => Assert.False(await VerifyAsync("123456"));

    [Fact]
    public async Task Verify_DataProtectionKeysChanged_Fails()
    {
        var code = await IssueAsync();
        await using var scope = _host.CreateScope();
        var otherKeys = new AccountCodeStore(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>(), new EphemeralDataProtectionProvider(), _host.Time);

        Assert.False(await otherKeys.VerifyAsync(_userId, AccountCodePurposes.ResetPassword, code, Stamp, Ct));
    }

    [Fact]
    public async Task Issue_Again_ReplacesTheEarlierCode()
    {
        var first = await IssueAsync();
        _host.Time.Advance(AccountCodeStore.MinInterval);

        var second = await IssueAsync();

        Assert.Equal(first == second, await VerifyAsync(first));
        Assert.True(await VerifyAsync(second));
    }

    [Fact]
    public async Task Consume_UsedCode_NoLongerWorks()
    {
        var code = await IssueAsync();

        await StoreAsync(async store => { await store.ConsumeAsync(_userId, AccountCodePurposes.ResetPassword, Ct); return 0; });

        Assert.False(await VerifyAsync(code));
    }

    [Fact]
    public async Task Consume_NothingSent_ChangesNothing()
    {
        await StoreAsync(async store => { await store.ConsumeAsync(_userId, AccountCodePurposes.ResetPassword, Ct); return 0; });

        await using var scope = _host.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AccountCodes.ToListAsync(Ct));
    }

    [Fact]
    public async Task Codes_AreStoredEncrypted()
    {
        var code = await IssueAsync();

        Assert.DoesNotContain(code, (await RowAsync()).ProtectedCode!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CanSend_OncePerMinute()
    {
        Assert.True(await CanSendAsync());
        await IssueAsync();

        Assert.False(await CanSendAsync());
        _host.Time.Advance(AccountCodeStore.MinInterval);
        Assert.True(await CanSendAsync());
    }

    [Fact]
    public async Task CanSend_FivePerHour_ThenAfterTheHourAgain()
    {
        for (var sent = 0; sent < AccountCodeStore.MaxPerHour; sent++)
        {
            await IssueAsync();
            _host.Time.Advance(AccountCodeStore.MinInterval);
        }

        Assert.False(await CanSendAsync());
        _host.Time.Advance(TimeSpan.FromHours(1) - (AccountCodeStore.MinInterval * AccountCodeStore.MaxPerHour));
        Assert.True(await CanSendAsync());
        await IssueAsync();
        Assert.Equal(1, (await RowAsync()).SentInWindow);
    }

    [Fact]
    public async Task Issue_WithinTheMinute_IsRefused()
    {
        await IssueAsync();

        await Assert.ThrowsAsync<AccountCodeTooSoonException>(IssueAsync);
        Assert.Equal(1, (await RowAsync()).SentInWindow);
    }

    [Fact]
    public async Task Issue_SixthInTheHour_IsRefused()
    {
        for (var sent = 0; sent < AccountCodeStore.MaxPerHour; sent++)
        {
            await IssueAsync();
            _host.Time.Advance(AccountCodeStore.MinInterval);
        }

        await Assert.ThrowsAsync<AccountCodeTooSoonException>(IssueAsync);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Issue_TwoRequestsAtOnce_OnlyOneGetsACode(bool sentBefore)
    {
        if (sentBefore)
        {
            await IssueAsync();
            _host.Time.Advance(AccountCodeStore.MinInterval);
        }

        var results = await Task.WhenAll(TryIssueAsync(), TryIssueAsync());

        Assert.Single(results, result => result is not null);
        var row = await RowAsync();
        Assert.Equal(sentBefore ? 2 : 1, row.SentInWindow);
        Assert.True(await VerifyAsync(results.Single(result => result is not null)!));
    }

    [Fact]
    public async Task VerifyNothing_AnyCode_Fails() =>
        Assert.False(await StoreAsync(store => store.VerifyNothingAsync("123456", Ct)));

    [Fact]
    public async Task CanSend_IsPerPurpose()
    {
        await IssueAsync();

        Assert.True(await StoreAsync(store => store.CanSendAsync(_userId, AccountCodePurposes.ConfirmEmail, Ct)));
    }

    [Theory]
    [InlineData("ChangeEmail:new@neurail.test", "ChangeEmail")]
    [InlineData("ResetPassword", "ResetPassword")]
    public void KindOf_Purpose_IsThePartBeforeTheColon(string purpose, string kind) => Assert.Equal(kind, AccountCodePurposes.KindOf(purpose));

    [Fact]
    public void KindOf_Null_Throws() => Assert.Throws<ArgumentNullException>(() => AccountCodePurposes.KindOf(null!));

    [Theory]
    [InlineData(null, "")]
    [InlineData("12 34-56", "123456")]
    [InlineData("12345678901234567890", "1234567890123456")]
    public void Normalize_TypedCode_DropsSeparatorsAndLength(string? typed, string expected) => Assert.Equal(expected, AccountCodeStore.Normalize(typed));

    [Fact]
    public async Task Issue_NoUser_Throws() =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => StoreAsync(store => store.IssueAsync(string.Empty, AccountCodePurposes.ResetPassword, Stamp, Ct)));

    [Fact]
    public async Task Provider_ThroughIdentity_ResetsThePasswordOnceWithTheCode()
    {
        await using var scope = _host.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        var user = (await users.FindByIdAsync(_userId))!;

        var code = await users.GeneratePasswordResetTokenAsync(user);

        Assert.Matches(SixDigits(), code);
        Assert.True((await users.ResetPasswordAsync(user, code, "a brand new passphrase")).Succeeded);
        Assert.False((await users.ResetPasswordAsync(user, code, "another new passphrase")).Succeeded);
    }

    [Fact]
    public async Task Provider_ThroughIdentity_ChangesTheEmailOnlyToTheAddressTheCodeWasSentTo()
    {
        await using var scope = _host.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        var user = (await users.FindByIdAsync(_userId))!;

        var code = await users.GenerateChangeEmailTokenAsync(user, "new@neurail.test");

        Assert.False((await users.ChangeEmailAsync(user, "other@neurail.test", code)).Succeeded);
        Assert.True((await users.ChangeEmailAsync(user, "new@neurail.test", code)).Succeeded);
        Assert.Equal("new@neurail.test", user.Email);
    }

    [Fact]
    public async Task Provider_NeverOffersTwoFactorSignIn()
    {
        await using var scope = _host.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        var provider = scope.ServiceProvider.GetRequiredService<EmailCodeTokenProvider>();

        Assert.False(await provider.CanGenerateTwoFactorTokenAsync(users, (await users.FindByIdAsync(_userId))!));
    }

    [Fact]
    public async Task Provider_MissingManagerOrUser_Throws()
    {
        await using var scope = _host.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        var provider = scope.ServiceProvider.GetRequiredService<EmailCodeTokenProvider>();
        var user = new NeuRailUser();

        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.GenerateAsync("ResetPassword", null!, user));
        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.GenerateAsync("ResetPassword", users, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.ValidateAsync("ResetPassword", "123456", null!, user));
        await Assert.ThrowsAsync<ArgumentNullException>(() => provider.ValidateAsync("ResetPassword", "123456", users, null!));
    }

    private static string Wrong(string code) => code == "000000" ? "000001" : "000000";

    private Task<string> IssueAsync() => StoreAsync(store => store.IssueAsync(_userId, AccountCodePurposes.ResetPassword, Stamp, Ct));

    private async Task<string?> TryIssueAsync()
    {
        try
        {
            return await IssueAsync();
        }
        catch (AccountCodeTooSoonException)
        {
            return null;
        }
    }

    private Task<bool> VerifyAsync(string code) => StoreAsync(store => store.VerifyAsync(_userId, AccountCodePurposes.ResetPassword, code, Stamp, Ct));

    private Task<bool> CanSendAsync() => StoreAsync(store => store.CanSendAsync(_userId, AccountCodePurposes.ResetPassword, Ct));

    // Each call in its own scope, as each request has its own database context.
    private async Task<T> StoreAsync<T>(Func<AccountCodeStore, Task<T>> action)
    {
        await using var scope = _host.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AccountCodeStore>());
    }

    private async Task<AccountCode> RowAsync()
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AccountCodes.SingleAsync(Ct);
    }

    [GeneratedRegex("^[0-9]{6}$")]
    private static partial Regex SixDigits();
}
