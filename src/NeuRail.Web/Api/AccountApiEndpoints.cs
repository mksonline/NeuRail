using System.Security.Claims;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Mail;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Identity;

namespace NeuRail.Web.Api;

/// <summary>
/// The signed-in user's account: <c>/api/v1/account</c>, for the Security and Profile pages (owner decision Q17,
/// R1.43, R1.44) and the settings menu's Sign out. A wrong password or code answers 400 with the field, a locked
/// account 423; never 401, which the pages take for an expired session.
/// </summary>
internal static class AccountApiEndpoints
{
    /// <summary>Maps the account endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapAccountApiEndpoints(this RouteGroupBuilder api)
    {
        var account = api.MapGroup("/account");
        account.MapGet(string.Empty, GetAsync);

        // Everything that checks a password or a code, or sends a code: limited per address as well.
        var checks = account.MapGroup(string.Empty).RequireRateLimiting(RateLimits.Account);
        account.MapPut("/profile", (ProfileInputDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.SaveProfileAsync(user, input, cancellationToken)));
        checks.MapPost("/email/code", (EmailCodeRequestDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.SendEmailCodeAsync(user, input, cancellationToken)));
        checks.MapPost("/email", (EmailChangeDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.ChangeEmailAsync(user, input, cancellationToken)));
        checks.MapPut("/email", (EmailSetDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.SetEmailAsync(user, input, cancellationToken)));
        checks.MapPut("/username", (UserNameChangeDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.ChangeUserNameAsync(user, input, cancellationToken)));
        checks.MapPut("/password", (PasswordChangeDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.ChangePasswordAsync(user, input, cancellationToken)));
        checks.MapPost("/password/code", (ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.SendPasswordCodeAsync(user, cancellationToken)));
        checks.MapPost("/password/reset", (PasswordResetDto input, ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users, CancellationToken cancellationToken) =>
            RunAsync(principal, users, user => accounts.ResetPasswordAsync(user, input, cancellationToken)));
        account.MapPost("/sign-out", async (AccountService accounts) =>
        {
            await accounts.SignOutAsync();
            return TypedResults.NoContent();
        });
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal principal, AccountService accounts, UserManager<NeuRailUser> users) =>
        await users.GetUserAsync(principal) is { } user ? TypedResults.Ok(accounts.ToDto(user)) : TypedResults.NotFound();

    // The signed-in account, or 404 when it no longer exists.
    private static async Task<IResult> RunAsync(ClaimsPrincipal principal, UserManager<NeuRailUser> users, Func<NeuRailUser, Task<AccountOutcome>> change) =>
        await users.GetUserAsync(principal) is { } user ? ToResult(await change(user)) : TypedResults.NotFound();

    private static IResult ToResult(AccountOutcome outcome) => outcome.Kind switch
    {
        AccountOutcomeKind.Done when outcome.Account is { } account => TypedResults.Ok(account),
        AccountOutcomeKind.Done => TypedResults.NoContent(),
        AccountOutcomeKind.Invalid => TypedResults.ValidationProblem(outcome.Errors!, title: "Check the highlighted fields."),
        AccountOutcomeKind.Locked => TypedResults.Problem(
            statusCode: StatusCodes.Status423Locked,
            title: "Too many wrong passwords or codes.",
            detail: "For your safety, wait 15 minutes and try again. You stay signed in here; signing in elsewhere is blocked until then."),
        AccountOutcomeKind.MailUnavailable => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "This server can't send email.",
            detail: "This server can't send email yet, so it can't send you a code. Ask the administrator to set up email."),
        AccountOutcomeKind.TooSoon => TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Codes were sent a moment ago.",
            detail: "You've asked for a code a moment ago. Wait a minute, then try again; an account gets at most five codes an hour."),
        _ => TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The email couldn't be sent.", detail: new MailNotSentException().Message),
    };
}
