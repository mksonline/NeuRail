using NeuRail.Infrastructure.Accounts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Mail;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Identity;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The account's sign-in, Security and Profile changes (owner decision Q17, R1.43–R1.46), for the account API and the
/// account pages. Every check of a password or a code refuses a locked account and counts a wrong answer toward the
/// lockout, which Identity's own change methods don't do. A rejected change is thrown away before anything else is
/// saved. Codes go only to a confirmed email; change notices go to it from the mail queue.
/// </summary>
internal sealed class AccountService(
    UserManager<NeuRailUser> users,
    SignInManager<NeuRailUser> signIn,
    NeuRailDbContext db,
    AccountCodeStore codes,
    IMailSender mail,
    AccountMailQueue queue,
    AuditLog audit,
    IPasswordHasher<NeuRailUser> hasher,
    IHttpContextAccessor http,
    TimeProvider time,
    ILogger<AccountService> logger)
{
    private const string WrongCode = "That code is wrong or has expired. Check it, or send a new one.";
    private const string WrongPassword = "That isn't your current password.";
    private const string NotAnAddress = "Enter an email address, such as ada@example.com.";
    private const int MaxCountAttempts = 5;

    /// <summary>The shortest time a password reset with a code takes to answer, whatever the outcome.</summary>
    internal static readonly TimeSpan MinResetDuration = TimeSpan.FromMilliseconds(500);
    private static string? _dummyHash;

    private DateTimeOffset Now => time.GetUtcNow();

    private string? IpAddress => http.HttpContext?.Connection.RemoteIpAddress?.ToString();

    // Checked when no account matches a sign-in, so an unknown name takes as long as a wrong password.
    private string DummyHash => _dummyHash ??= hasher.HashPassword(new NeuRailUser(), Guid.NewGuid().ToString("N"));

    /// <summary>
    /// The account an email or username names: text with <c>@</c> is an email, anything else a username (a username
    /// can't contain <c>@</c>).
    /// </summary>
    /// <param name="identifier">What was typed.</param>
    /// <returns>The account, or <see langword="null"/>.</returns>
    public async Task<NeuRailUser?> FindByEmailOrUserNameAsync(string? identifier)
    {
        var text = identifier?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > AccountPages.MaxEmailLength)
        {
            return null;
        }

        return text.Contains('@', StringComparison.Ordinal) ? await users.FindByEmailAsync(text) : await users.FindByNameAsync(text);
    }

    /// <summary>
    /// Signs in with an email or username; an unknown name and a locked account cost the same time as a wrong
    /// password. A locked account gives <see cref="SignInResult.LockedOut"/> for the audit log; the page shows it as a
    /// wrong password, so it doesn't tell whether the account exists.
    /// </summary>
    /// <param name="identifier">The email or username.</param>
    /// <param name="password">The password.</param>
    /// <returns>The result and the matched account, if any.</returns>
    public async Task<(SignInResult Result, NeuRailUser? User)> PasswordSignInAsync(string identifier, string password)
    {
        if (await FindByEmailOrUserNameAsync(identifier) is not { } user)
        {
            _ = hasher.VerifyHashedPassword(new NeuRailUser(), DummyHash, password);
            return (SignInResult.Failed, null);
        }

        if (await users.IsLockedOutAsync(user))
        {
            // Identity refuses a locked account before checking the password: check one anyway for the same timing.
            _ = hasher.VerifyHashedPassword(new NeuRailUser(), DummyHash, password);
            return (SignInResult.LockedOut, user);
        }

        return (await signIn.PasswordSignInAsync(user, password, isPersistent: false, lockoutOnFailure: true), user);
    }

    /// <summary>The account as the pages show it.</summary>
    /// <param name="user">The account.</param>
    /// <returns>The account's details.</returns>
    public AccountDto ToDto(NeuRailUser user) => new(
        user.UserName ?? string.Empty,
        AccountRules.HasUserName(user.UserName),
        user.Email,
        user.EmailConfirmed,
        user.FullName,
        user.PhoneNumber,
        user.DateOfBirth,
        mail.IsAvailable);

    /// <summary>Saves the full name, phone and date of birth; the security stamp stays, so nobody is signed out.</summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The profile.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> SaveProfileAsync(NeuRailUser user, ProfileInputDto input, CancellationToken cancellationToken)
    {
        var fullName = AccountRules.Optional(input.FullName);
        var phoneNumber = AccountRules.Optional(input.PhoneNumber);
        var errors = new Dictionary<string, string[]>();
        Add(errors, "fullName", AccountRules.FullNameProblem(fullName));
        Add(errors, "phoneNumber", AccountRules.PhoneProblem(phoneNumber));
        // Today anywhere on Earth: east of UTC, the browser's today is UTC's tomorrow.
        Add(errors, "dateOfBirth", AccountRules.DateOfBirthProblem(input.DateOfBirth, DateOnly.FromDateTime(Now.UtcDateTime).AddDays(1)));
        if (errors.Count > 0)
        {
            return AccountOutcome.Invalid(errors);
        }

        user.FullName = fullName;
        user.DateOfBirth = input.DateOfBirth;
        if (phoneNumber != user.PhoneNumber)
        {
            (user.PhoneNumber, user.PhoneNumberConfirmed) = (phoneNumber, false);
        }

        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            await DiscardChangesAsync(user);
            return AccountOutcome.Invalid(Problems(result));
        }

        await audit.WriteAsync(new AuditEntry(AuditEventTypes.ProfileUpdated, user.Id, user.WorkspaceId, null, IpAddress), cancellationToken);
        return AccountOutcome.Done(ToDto(user));
    }

    /// <summary>
    /// Sends a code to confirm the current email, or to move to another one. Moving needs the current password, so a
    /// borrowed session can't take the account to an address its owner doesn't have.
    /// </summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The address and, to move, the current password.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> SendEmailCodeAsync(NeuRailUser user, EmailCodeRequestDto input, CancellationToken cancellationToken)
    {
        if (!MailAddresses.TryNormalize(input.Email, out var email))
        {
            return AccountOutcome.Invalid("email", NotAnAddress);
        }

        if (!mail.IsAvailable)
        {
            return AccountOutcome.MailUnavailable;
        }

        var confirming = string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase);
        if (confirming && user.EmailConfirmed)
        {
            return AccountOutcome.Invalid("email", "This email is confirmed already.");
        }

        if (!confirming)
        {
            if (await CheckPasswordAsync(user, input.CurrentPassword) is { } refused)
            {
                return refused;
            }

            if (await users.FindByEmailAsync(email) is { } other && other.Id != user.Id)
            {
                return AccountOutcome.Invalid("email", "Another account uses this email.");
            }
        }

        var purpose = confirming ? AccountCodePurposes.ConfirmEmail : AccountCodePurposes.ChangeEmail;
        if (!await codes.CanSendAsync(user.Id, purpose, cancellationToken))
        {
            return AccountOutcome.TooSoon;
        }

        if (await TryIssueAsync(() => confirming ? users.GenerateEmailConfirmationTokenAsync(user) : users.GenerateChangeEmailTokenAsync(user, email)) is not { } code)
        {
            return AccountOutcome.TooSoon;
        }

        return await SendCodeAsync(user, email, purpose, code, cancellationToken);
    }

    /// <summary>Confirms the current email, or moves to the new one, with the code sent to that address.</summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The address and the code.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> ChangeEmailAsync(NeuRailUser user, EmailChangeDto input, CancellationToken cancellationToken)
    {
        if (!MailAddresses.TryNormalize(input.Email, out var email))
        {
            return AccountOutcome.Invalid("email", NotAnAddress);
        }

        if (await users.IsLockedOutAsync(user))
        {
            return AccountOutcome.Locked;
        }

        var (oldEmail, wasConfirmed) = (user.Email, user.EmailConfirmed);
        var confirming = string.Equals(email, oldEmail, StringComparison.OrdinalIgnoreCase);
        var code = AccountCodeStore.Normalize(input.Code);
        var result = confirming ? await users.ConfirmEmailAsync(user, code) : await users.ChangeEmailAsync(user, email, code);
        if (!result.Succeeded)
        {
            return await FailedCodeAsync(user, result);
        }

        if (!confirming && string.Equals(user.UserName, oldEmail, StringComparison.OrdinalIgnoreCase)
            && !(await users.SetUserNameAsync(user, email)).Succeeded)
        {
            // An account that signs in with its email does so with the new one; if that name is somehow taken, it
            // keeps its old name, and the new email still signs in.
            user = await DiscardChangesAsync(user);
        }

        await codes.ConsumeAsync(user.Id, confirming ? AccountCodePurposes.ConfirmEmail : AccountCodePurposes.ChangeEmail, cancellationToken);
        await users.ResetAccessFailedCountAsync(user);
        await signIn.RefreshSignInAsync(user);
        if (!confirming && wasConfirmed && oldEmail is not null)
        {
            Notify(oldEmail, AccountMessages.EmailChanged(email, Now));
        }

        await audit.WriteAsync(
            new AuditEntry(confirming ? AuditEventTypes.EmailConfirmed : AuditEventTypes.EmailChanged, user.Id, user.WorkspaceId, null, IpAddress),
            cancellationToken);
        return AccountOutcome.Done(ToDto(user));
    }

    /// <summary>
    /// Moves to another email without a code, only on a server that can't send email: the address stays unconfirmed, so
    /// no code goes to it until email is set up and the owner confirms it.
    /// </summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The new address and the current password.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> SetEmailAsync(NeuRailUser user, EmailSetDto input, CancellationToken cancellationToken)
    {
        if (mail.IsAvailable)
        {
            return AccountOutcome.Invalid("email", "This server sends email, so confirm the new address with a code.");
        }

        if (!MailAddresses.TryNormalize(input.Email, out var email))
        {
            return AccountOutcome.Invalid("email", NotAnAddress);
        }

        if (string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return AccountOutcome.Invalid("email", "That's your email already.");
        }

        if (await CheckPasswordAsync(user, input.CurrentPassword) is { } refused)
        {
            return refused;
        }

        var oldEmail = user.Email;
        var result = await users.SetEmailAsync(user, email);
        if (!result.Succeeded)
        {
            await DiscardChangesAsync(user);
            return AccountOutcome.Invalid(Problems(result));
        }

        if (string.Equals(user.UserName, oldEmail, StringComparison.OrdinalIgnoreCase) && !(await users.SetUserNameAsync(user, email)).Succeeded)
        {
            // The email is saved already. As in ChangeEmailAsync, an account whose username can't follow keeps its
            // old one, and the new email still signs in.
            user = await DiscardChangesAsync(user);
        }

        await signIn.RefreshSignInAsync(user);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.EmailChanged, user.Id, user.WorkspaceId, null, IpAddress), cancellationToken);
        return AccountOutcome.Done(ToDto(user));
    }

    /// <summary>Changes the username, after the current password.</summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The new name and the current password.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> ChangeUserNameAsync(NeuRailUser user, UserNameChangeDto input, CancellationToken cancellationToken)
    {
        var userName = input.UserName?.Trim();
        if (AccountRules.UserNameProblem(userName) is { } problem)
        {
            return AccountOutcome.Invalid("userName", problem);
        }

        if (string.Equals(userName, user.UserName, StringComparison.Ordinal))
        {
            return AccountOutcome.Invalid("userName", "That's your username already.");
        }

        if (await CheckPasswordAsync(user, input.CurrentPassword) is { } refused)
        {
            return refused;
        }

        var result = await users.SetUserNameAsync(user, userName);
        if (!result.Succeeded)
        {
            await DiscardChangesAsync(user);
            return AccountOutcome.Invalid(Problems(result));
        }

        await signIn.RefreshSignInAsync(user);
        NotifyConfirmed(user, AccountMessages.UserNameChanged(Now));
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.UserNameChanged, user.Id, user.WorkspaceId, userName, IpAddress), cancellationToken);
        return AccountOutcome.Done(ToDto(user));
    }

    /// <summary>Changes the password, after the current one.</summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The current and new passwords.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> ChangePasswordAsync(NeuRailUser user, PasswordChangeDto input, CancellationToken cancellationToken)
    {
        if (AccountRules.PasswordProblem(input.NewPassword) is { } problem)
        {
            return AccountOutcome.Invalid("newPassword", problem);
        }

        if (await CheckPasswordAsync(user, input.CurrentPassword) is { } refused)
        {
            return refused;
        }

        var result = await users.ChangePasswordAsync(user, input.CurrentPassword!, input.NewPassword);
        if (!result.Succeeded)
        {
            await DiscardChangesAsync(user);
            return AccountOutcome.Invalid(Problems(result));
        }

        await signIn.RefreshSignInAsync(user);
        NotifyConfirmed(user, AccountMessages.PasswordChanged(Now));
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.PasswordChanged, user.Id, user.WorkspaceId, null, IpAddress), cancellationToken);
        return AccountOutcome.Done();
    }

    /// <summary>Sends a password code to the signed-in account's confirmed email.</summary>
    /// <param name="user">The account.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> SendPasswordCodeAsync(NeuRailUser user, CancellationToken cancellationToken)
    {
        if (!mail.IsAvailable)
        {
            return AccountOutcome.MailUnavailable;
        }

        if (user is not { EmailConfirmed: true, Email: { } email })
        {
            return AccountOutcome.Invalid("email", "Confirm your email first: codes go only to a confirmed email.");
        }

        if (!await codes.CanSendAsync(user.Id, AccountCodePurposes.ResetPassword, cancellationToken))
        {
            return AccountOutcome.TooSoon;
        }

        if (await TryIssueAsync(() => users.GeneratePasswordResetTokenAsync(user)) is not { } code)
        {
            return AccountOutcome.TooSoon;
        }

        return await SendCodeAsync(user, email, AccountCodePurposes.ResetPassword, code, cancellationToken);
    }

    /// <summary>Changes the signed-in account's password with a code sent to its email.</summary>
    /// <param name="user">The account.</param>
    /// <param name="input">The code and the new password.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The outcome.</returns>
    public async Task<AccountOutcome> ResetPasswordAsync(NeuRailUser user, PasswordResetDto input, CancellationToken cancellationToken)
    {
        if (AccountRules.PasswordProblem(input.NewPassword) is { } problem)
        {
            return AccountOutcome.Invalid("newPassword", problem);
        }

        if (await users.IsLockedOutAsync(user))
        {
            return AccountOutcome.Locked;
        }

        var result = await users.ResetPasswordAsync(user, AccountCodeStore.Normalize(input.Code), input.NewPassword);
        if (!result.Succeeded)
        {
            return await FailedCodeAsync(user, result);
        }

        await FinishResetAsync(user, IpAddress, cancellationToken);
        await signIn.RefreshSignInAsync(user);
        return AccountOutcome.Done();
    }

    /// <summary>
    /// Queues a password code for the Forgot password? page. The page answers the same way whatever matches; the
    /// worker decides, through <see cref="SendResetCodeAsync"/>, whether a code goes out.
    /// </summary>
    /// <param name="identifier">The email or username typed.</param>
    public void RequestPasswordReset(string identifier)
    {
        if (!queue.TryEnqueue(new ResetCodeJob(identifier, IpAddress)))
        {
            logger.LogWarning("The account mail queue is full; a password code request was dropped");
        }
    }

    /// <summary>
    /// The worker's half of <see cref="RequestPasswordReset"/>: sends a code if the email or username matches an
    /// account with a confirmed email that isn't locked and wasn't sent one too recently.
    /// </summary>
    /// <param name="job">The request.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that completes when the code was sent, or nothing was due.</returns>
    public async Task SendResetCodeAsync(ResetCodeJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var user = await FindByEmailOrUserNameAsync(job.Identifier);

        // The matched username or a fixed text: what was typed may be a mistyped password, so it isn't kept.
        await audit.WriteAsync(
            new AuditEntry(AuditEventTypes.PasswordResetRequested, user?.Id, user?.WorkspaceId, user?.UserName ?? "unknown account", job.IpAddress),
            cancellationToken);
        if (user is not { EmailConfirmed: true, Email: { } email } || !mail.IsAvailable || await users.IsLockedOutAsync(user)
            || !await codes.CanSendAsync(user.Id, AccountCodePurposes.ResetPassword, cancellationToken))
        {
            return;
        }

        if (await TryIssueAsync(() => users.GeneratePasswordResetTokenAsync(user)) is not { } code)
        {
            return;
        }

        var (subject, body) = AccountMessages.Code(AccountCodePurposes.ResetPassword, code);
        await mail.SendAsync(email, subject, body, cancellationToken);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.AccountCodeSent, user.Id, user.WorkspaceId, AccountCodePurposes.ResetPassword, job.IpAddress), cancellationToken);
    }

    /// <summary>
    /// Resets a password with a code from the Forgot password? page. Every failure gives the same answer, so the page
    /// can't tell an unknown account, a wrong code and a locked account apart; a wrong code still counts.
    /// </summary>
    /// <param name="identifier">The email or username.</param>
    /// <param name="code">The code.</param>
    /// <param name="newPassword">The new password; the page checked its length.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns><see langword="true"/> when the password changed.</returns>
    public async Task<bool> ResetPasswordWithCodeAsync(string identifier, string code, string newPassword, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var reset = await ResetPasswordWithCodeCoreAsync(identifier, code, newPassword, cancellationToken);

        // Every answer takes at least the same time, so the timing doesn't tell whether the account exists.
        var remaining = MinResetDuration - time.GetElapsedTime(started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, time, cancellationToken);
        }

        return reset;
    }

    private async Task<bool> ResetPasswordWithCodeCoreAsync(string identifier, string code, string newPassword, CancellationToken cancellationToken)
    {
        if (await FindByEmailOrUserNameAsync(identifier) is not { EmailConfirmed: true } user || await users.IsLockedOutAsync(user))
        {
            // No code check or password hash would run: do comparable work instead.
            _ = await codes.VerifyNothingAsync(code, cancellationToken);
            _ = hasher.VerifyHashedPassword(new NeuRailUser(), DummyHash, newPassword);
            return false;
        }

        var result = await users.ResetPasswordAsync(user, AccountCodeStore.Normalize(code), newPassword);
        if (!result.Succeeded)
        {
            await FailedCodeAsync(user, result);
            return false;
        }

        await FinishResetAsync(user, IpAddress, cancellationToken);
        return true;
    }

    /// <summary>Signs the current session out.</summary>
    /// <returns>A task that completes when the cookie is gone.</returns>
    public Task SignOutAsync() => signIn.SignOutAsync();

    // Issues a code through Identity; null when another request took the sending slot at the same moment.
    private static async Task<string?> TryIssueAsync(Func<Task<string>> issue)
    {
        try
        {
            return await issue();
        }
        catch (AccountCodeTooSoonException)
        {
            return null;
        }
    }

    private static void Add(Dictionary<string, string[]> errors, string field, string? problem)
    {
        if (problem is not null)
        {
            errors[field] = [problem];
        }
    }

    // Identity's errors as fields and plain sentences.
    private static Dictionary<string, string[]> Problems(IdentityResult result) =>
        result.Errors
            .Select(error => error.Code switch
            {
                nameof(IdentityErrorDescriber.InvalidToken) => ("code", WrongCode),
                nameof(IdentityErrorDescriber.PasswordMismatch) => ("currentPassword", WrongPassword),
                nameof(IdentityErrorDescriber.PasswordTooShort) => ("newPassword", "Use 12 characters or more."),
                nameof(IdentityErrorDescriber.DuplicateUserName) => ("userName", "That username is taken."),
                nameof(IdentityErrorDescriber.InvalidUserName) => ("userName", "Use 3 to 64 letters, digits, dots, hyphens or underscores."),
                nameof(IdentityErrorDescriber.DuplicateEmail) => ("email", "Another account uses this email."),
                nameof(IdentityErrorDescriber.InvalidEmail) => ("email", NotAnAddress),
                _ => (string.Empty, error.Description),
            })
            .GroupBy(problem => problem.Item1)
            .ToDictionary(group => group.Key, group => group.Select(problem => problem.Item2).Distinct().ToArray());

    // Checks the current password with the lockout: a locked account is refused, and a wrong password counts.
    private async Task<AccountOutcome?> CheckPasswordAsync(NeuRailUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return AccountOutcome.Invalid("currentPassword", "Enter your current password.");
        }

        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        return result.Succeeded ? null
            : result.IsLockedOut ? AccountOutcome.Locked
            : AccountOutcome.Invalid("currentPassword", WrongPassword);
    }

    // A failed code check: Identity's half-made change is dropped, and a wrong code counts toward the lockout. A
    // concurrency failure (another request changed the account meanwhile) gets the wrong-code answer and counts too, so
    // parallel guesses can't tell a right code from a wrong one, and each of them counts.
    private async Task<AccountOutcome> FailedCodeAsync(NeuRailUser user, IdentityResult result)
    {
        user = await DiscardChangesAsync(user);
        if (!result.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.InvalidToken) or nameof(IdentityErrorDescriber.ConcurrencyFailure)))
        {
            return AccountOutcome.Invalid(Problems(result));
        }

        for (var attempt = 0; attempt < MaxCountAttempts; attempt++)
        {
            if ((await users.AccessFailedAsync(user)).Succeeded)
            {
                return await users.IsLockedOutAsync(user) ? AccountOutcome.Locked : AccountOutcome.Invalid("code", WrongCode);
            }

            user = await DiscardChangesAsync(user);
        }

        // The failure couldn't be counted: refuse as if locked rather than let the try go uncounted.
        return AccountOutcome.Locked;
    }

    // Identity changes the account before it checks the change; after a refusal those changes must not be saved with
    // whatever is saved next (such as an audit entry), so the account is read again.
    private async Task<NeuRailUser> DiscardChangesAsync(NeuRailUser user)
    {
        db.ChangeTracker.Clear();
        return await users.FindByIdAsync(user.Id) ?? user;
    }

    private async Task<AccountOutcome> SendCodeAsync(NeuRailUser user, string to, string purpose, string code, CancellationToken cancellationToken)
    {
        var (subject, body) = AccountMessages.Code(purpose, code);
        try
        {
            await mail.SendAsync(to, subject, body, cancellationToken);
        }
        catch (MailNotSentException exception)
        {
            // Only the exception types: a mail server's answer often repeats the address, and the failure is the
            // server's, whatever the code was for.
            logger.LogWarning("An account code couldn't be sent: {Failure}", MailNotSentException.Describe(exception));
            return AccountOutcome.MailFailed;
        }

        await audit.WriteAsync(new AuditEntry(AuditEventTypes.AccountCodeSent, user.Id, user.WorkspaceId, purpose, IpAddress), cancellationToken);
        return AccountOutcome.Done();
    }

    private async Task FinishResetAsync(NeuRailUser user, string? ipAddress, CancellationToken cancellationToken)
    {
        await codes.ConsumeAsync(user.Id, AccountCodePurposes.ResetPassword, cancellationToken);
        await users.ResetAccessFailedCountAsync(user);
        NotifyConfirmed(user, AccountMessages.PasswordChanged(Now));
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.PasswordReset, user.Id, user.WorkspaceId, null, ipAddress), cancellationToken);
    }

    // A notice to the account's confirmed email, from the queue, so a slow mail server holds nothing up.
    private void NotifyConfirmed(NeuRailUser user, (string Subject, string Body) message)
    {
        if (user is { EmailConfirmed: true, Email: { } email })
        {
            Notify(email, message);
        }
    }

    private void Notify(string to, (string Subject, string Body) message)
    {
        if (mail.IsAvailable && !queue.TryEnqueue(new NoticeJob(to, message.Subject, message.Body)))
        {
            logger.LogWarning("The account mail queue is full; a change notice was dropped");
        }
    }
}
