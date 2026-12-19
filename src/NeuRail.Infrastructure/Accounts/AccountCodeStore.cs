using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Accounts;

/// <summary>
/// Issues and checks the 6-digit account codes (DEC-037): random digits, kept encrypted, valid for
/// <see cref="Lifetime"/> and until the account's security stamp changes, burned after
/// <see cref="MaxFailedAttempts"/> wrong tries. A code works only after it was sent, and it is used up once the change
/// it allows has been made. Sending is limited per account and purpose: one code a minute and
/// <see cref="MaxPerHour"/> an hour.
/// </summary>
/// <param name="db">The database.</param>
/// <param name="protection">Encrypts the codes at rest.</param>
/// <param name="time">The clock.</param>
public sealed class AccountCodeStore(NeuRailDbContext db, IDataProtectionProvider protection, TimeProvider time)
{
    /// <summary>How long a code works after it was sent.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The shortest time between two codes for the same account and purpose.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

    /// <summary>Wrong tries that burn a code.</summary>
    public const int MaxFailedAttempts = 5;

    /// <summary>Codes an account can be sent per purpose in an hour.</summary>
    public const int MaxPerHour = 5;

    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly IDataProtector _protector = protection.CreateProtector("Flowchemy.AccountCodes.v1"); // Old Flowchemy name kept (DEC-061): pending codes only decrypt under this purpose

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The code as the user may type it: spaces and hyphens taken out (so <c>123 456</c> works) and at most 16
    /// characters, so nothing long reaches the comparison.
    /// </summary>
    /// <param name="code">What the user typed.</param>
    /// <returns>The code to check.</returns>
    public static string Normalize(string? code) =>
        new([.. (code ?? string.Empty).Where(character => character is not (' ' or '-')).Take(16)]);

    /// <summary>Whether a code may be sent now: a minute after the last one, and fewer than five in the hour.</summary>
    /// <param name="userId">The account.</param>
    /// <param name="purpose">The purpose, such as <see cref="AccountCodePurposes.ResetPassword"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns><see langword="true"/> when a code may be sent.</returns>
    public async Task<bool> CanSendAsync(string userId, string purpose, CancellationToken cancellationToken)
    {
        var row = await FindAsync(userId, purpose, cancellationToken).ConfigureAwait(false);
        var now = Now;
        return row is null
            || (now - row.LastSentAt >= MinInterval && (now - row.WindowStartedAt >= Window || row.SentInWindow < MaxPerHour));
    }

    /// <summary>
    /// Makes a new code for the account and purpose, replacing any earlier one, and counts it as sent. The sending
    /// limits are checked and the code stored in one database step, so requests made at the same moment can't both
    /// get a code (<see cref="CanSendAsync"/> is only the early answer).
    /// </summary>
    /// <param name="userId">The account.</param>
    /// <param name="purpose">The full purpose; for an email change it ends with the new address.</param>
    /// <param name="securityStamp">The account's security stamp now.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The code to send: 6 digits.</returns>
    /// <exception cref="AccountCodeTooSoonException">The account was sent a code too recently, or too many this hour.</exception>
    public Task<string> IssueAsync(string userId, string purpose, string? securityStamp, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        return IssueAsync(userId, purpose, securityStamp, retry: true, cancellationToken);
    }

    /// <summary>
    /// Does the work of checking a code when there is no account to check it for: a database read and the decryption
    /// and comparison of a code, so a request for an unknown, unconfirmed or locked account takes about as long as
    /// one for a real account. It always fails.
    /// </summary>
    /// <param name="code">What the user typed.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns><see langword="false"/>.</returns>
    public async Task<bool> VerifyNothingAsync(string? code, CancellationToken cancellationToken)
    {
        var nobody = Guid.NewGuid().ToString();
        _ = await db.AccountCodes.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == nobody && candidate.Purpose == AccountCodePurposes.ResetPassword, cancellationToken)
            .ConfigureAwait(false);
        var expected = _protector.Unprotect(_protector.Protect(Secret(AccountCodePurposes.ResetPassword, "000000")));
        _ = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(Secret(AccountCodePurposes.ResetPassword, Normalize(code))));
        return false;
    }

    private async Task<string> IssueAsync(string userId, string purpose, string? securityStamp, bool retry, CancellationToken cancellationToken)
    {
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var now = Now;
        var kind = AccountCodePurposes.KindOf(purpose);
        var protectedCode = _protector.Protect(Secret(purpose, code));
        DateTime? expiresAt = now + Lifetime;
        var row = await db.AccountCodes.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId && candidate.Purpose == kind, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            row = new AccountCode
            {
                UserId = userId,
                Purpose = kind,
                WindowStartedAt = now,
                SentInWindow = 1,
                LastSentAt = now,
                ProtectedCode = protectedCode,
                SecurityStamp = securityStamp,
                ExpiresAt = expiresAt,
            };
            db.AccountCodes.Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                return code;
            }
            catch (DbUpdateException) when (retry)
            {
                // Another request added the account's first row at the same moment: use that one, within its limits.
                db.Entry(row).State = EntityState.Detached;
                return await IssueAsync(userId, purpose, securityStamp, retry: false, cancellationToken).ConfigureAwait(false);
            }
        }

        // Check the limits and take the slot in one update: of several requests at the same moment, only one matches.
        var id = row.Id;
        var lastAllowed = now - MinInterval;
        var windowOver = now - Window;
        var taken = await db.AccountCodes
            .Where(candidate => candidate.Id == id && candidate.LastSentAt <= lastAllowed
                && (candidate.WindowStartedAt <= windowOver || candidate.SentInWindow < MaxPerHour))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.SentInWindow, candidate => candidate.WindowStartedAt <= windowOver ? 1 : candidate.SentInWindow + 1)
                    .SetProperty(candidate => candidate.WindowStartedAt, candidate => candidate.WindowStartedAt <= windowOver ? now : candidate.WindowStartedAt)
                    .SetProperty(candidate => candidate.LastSentAt, now)
                    .SetProperty(candidate => candidate.ProtectedCode, protectedCode)
                    .SetProperty(candidate => candidate.SecurityStamp, securityStamp)
                    .SetProperty(candidate => candidate.ExpiresAt, expiresAt)
                    .SetProperty(candidate => candidate.FailedAttempts, 0),
                cancellationToken)
            .ConfigureAwait(false);
        return taken == 1 ? code : throw new AccountCodeTooSoonException();
    }

    /// <summary>
    /// Checks a code. Every check takes one of the <see cref="MaxFailedAttempts"/> tries before the comparison, in a
    /// single database update, so requests sent at the same moment can't share a try; a wrong answer on the last try
    /// burns the code. A code that has expired, was used, or predates a change of the security stamp is refused
    /// without counting.
    /// </summary>
    /// <param name="userId">The account.</param>
    /// <param name="purpose">The full purpose the code must have been sent for.</param>
    /// <param name="code">What the user typed.</param>
    /// <param name="securityStamp">The account's security stamp now.</param>
    /// <param name="cancellationToken">Cancels the read and save.</param>
    /// <returns><see langword="true"/> when the code is right and still valid.</returns>
    public async Task<bool> VerifyAsync(string userId, string purpose, string? code, string? securityStamp, CancellationToken cancellationToken)
    {
        var kind = AccountCodePurposes.KindOf(purpose);
        var row = await db.AccountCodes.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId && candidate.Purpose == kind, cancellationToken)
            .ConfigureAwait(false);
        if (row?.ProtectedCode is not { } protectedCode || Now > row.ExpiresAt || row.SecurityStamp != securityStamp)
        {
            return false;
        }

        // Take a try, only while this code is still there and has tries left.
        var taken = await db.AccountCodes
            .Where(candidate => candidate.Id == row.Id && candidate.ProtectedCode == protectedCode && candidate.FailedAttempts < MaxFailedAttempts)
            .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.FailedAttempts, candidate => candidate.FailedAttempts + 1), cancellationToken)
            .ConfigureAwait(false);
        if (taken == 0)
        {
            return false;
        }

        string expected;
        try
        {
            expected = _protector.Unprotect(protectedCode);
        }
        catch (CryptographicException)
        {
            // The Data Protection keys changed since the code was sent; it can't be checked, so it doesn't work.
            return false;
        }

        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(Secret(purpose, Normalize(code)))))
        {
            return true;
        }

        // The last try was wrong: burn the code.
        await db.AccountCodes
            .Where(candidate => candidate.Id == row.Id && candidate.ProtectedCode == protectedCode && candidate.FailedAttempts >= MaxFailedAttempts)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(candidate => candidate.ProtectedCode, (string?)null).SetProperty(candidate => candidate.ExpiresAt, (DateTime?)null),
                cancellationToken)
            .ConfigureAwait(false);
        return false;
    }

    /// <summary>Uses up the account's code for a purpose once the change it allowed has been made.</summary>
    /// <param name="userId">The account.</param>
    /// <param name="purpose">The purpose.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>A task that completes when the code no longer works.</returns>
    public async Task ConsumeAsync(string userId, string purpose, CancellationToken cancellationToken)
    {
        var kind = AccountCodePurposes.KindOf(purpose);
        await db.AccountCodes
            .Where(row => row.UserId == userId && row.Purpose == kind)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.ProtectedCode, (string?)null).SetProperty(row => row.ExpiresAt, (DateTime?)null).SetProperty(row => row.FailedAttempts, 0),
                cancellationToken)
            .ConfigureAwait(false);
    }

    // What is encrypted: the full purpose and the code, so a code sent for one address can't confirm another.
    private static string Secret(string purpose, string code) => purpose + "\n" + code;

    private Task<AccountCode?> FindAsync(string userId, string purpose, CancellationToken cancellationToken)
    {
        var kind = AccountCodePurposes.KindOf(purpose);
        return db.AccountCodes.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == userId && row.Purpose == kind, cancellationToken);
    }
}
