using NeuRail.Infrastructure.Data;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Account;

/// <summary>
/// Timing that could tell whether an account exists: a password reset with a code pads every answer to the same
/// minimum through the clock, and an unknown, unconfirmed or locked account does the work of a real check. The clock
/// and the password hasher are recorded, so nothing depends on the wall clock.
/// </summary>
public sealed class AccountTimingTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private const string NewPassword = "a brand new passphrase";
    private readonly NeuRailAppFactory _factory = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _factory.AddUserAsync("owner@neurail.test", Password, userName: "owner");
        await _factory.AddUserAsync("ada@neurail.test", Password, emailConfirmed: true);
        await _factory.AddUserAsync("bob@neurail.test", Password);
        var locked = await _factory.AddUserAsync("cy@neurail.test", Password, emailConfirmed: true);
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>();
        Assert.True((await users.SetLockoutEndDateAsync((await users.FindByIdAsync(locked.Id))!, DateTimeOffset.UtcNow.AddHours(1))).Succeeded);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData("nobody@neurail.test", true)]
    [InlineData("bob@neurail.test", true)]
    [InlineData("cy@neurail.test", true)]
    [InlineData("ada@neurail.test", false)]
    public async Task ResetPasswordWithCode_EveryFailure_SameAnswerPaddedThroughTheClock(string identifier, bool dummyWork)
    {
        var time = new RecordingTime();
        await using var scope = _factory.Services.CreateAsyncScope();
        var hasher = new CountingHasher(scope.ServiceProvider.GetRequiredService<IPasswordHasher<NeuRailUser>>());
        var accounts = ActivatorUtilities.CreateInstance<AccountService>(scope.ServiceProvider, time, hasher);

        var reset = await accounts.ResetPasswordWithCodeAsync(identifier, "123456", NewPassword, Ct);

        Assert.False(reset);
        Assert.Equal([AccountService.MinResetDuration], time.Delays);
        Assert.Equal(dummyWork ? 1 : 0, hasher.Verifications);
    }

    [Fact]
    public async Task ResetPasswordWithCode_SlowerThanTheMinimum_IsNotPaddedFurther()
    {
        var time = new RecordingTime { Elapsed = AccountService.MinResetDuration + TimeSpan.FromMilliseconds(1) };
        await using var scope = _factory.Services.CreateAsyncScope();
        var accounts = ActivatorUtilities.CreateInstance<AccountService>(scope.ServiceProvider, time);

        Assert.False(await accounts.ResetPasswordWithCodeAsync("nobody@neurail.test", "123456", NewPassword, Ct));

        Assert.Empty(time.Delays);
    }

    [Fact]
    public async Task PasswordSignIn_LockedAccount_ChecksADummyHashAndReportsTheLockout()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var hasher = new CountingHasher(scope.ServiceProvider.GetRequiredService<IPasswordHasher<NeuRailUser>>());
        var accounts = ActivatorUtilities.CreateInstance<AccountService>(scope.ServiceProvider, hasher);

        var (result, user) = await accounts.PasswordSignInAsync("cy@neurail.test", Password);

        Assert.True(result.IsLockedOut);
        Assert.Equal("cy@neurail.test", user?.Email);
        Assert.Equal(1, hasher.Verifications);
    }

    // Elapsed time is whatever the test sets; timers fire at once and record how long they were asked to wait.
    private sealed class RecordingTime : TimeProvider
    {
        private long _calls;

        public List<TimeSpan> Delays { get; } = [];

        public TimeSpan Elapsed { get; init; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        // The first read starts the measurement; every later one is Elapsed after it.
        public override long GetTimestamp() => Interlocked.Increment(ref _calls) == 1 ? 0 : Elapsed.Ticks;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (Delays)
            {
                Delays.Add(dueTime);
            }

            return System.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private sealed class CountingHasher(IPasswordHasher<NeuRailUser> inner) : IPasswordHasher<NeuRailUser>
    {
        private int _verifications;

        public int Verifications => _verifications;

        public string HashPassword(NeuRailUser user, string password) => inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(NeuRailUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifications);
            return inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
