using System.Security.Claims;
using System.Threading.RateLimiting;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The rate-limit policy names and how requests are counted (<c>docs/SECURITY.md</c>, rate limiting and audit): per
/// signed-in user, and per client address only for anonymous requests (R4.7), so the users behind one proxy don't share
/// a budget and one user can't get a new budget by changing address.
/// </summary>
public static class RateLimits
{
    /// <summary>Sign-in attempts.</summary>
    public const string SignIn = "sign-in";

    /// <summary>First-run setup.</summary>
    public const string Setup = "setup";

    /// <summary>Credential Test button.</summary>
    public const string CredentialTest = "credential-test";

    /// <summary>The account API's password and code checks and code sends (R1.43, R1.44).</summary>
    public const string Account = "account";

    /// <summary>Project imports (Iteration 1 · M5).</summary>
    public const string Import = "import";

    /// <summary>Workflow runs (Iteration 1 · M5), tool tests and the ontology check (M12e), which share one budget.</summary>
    public const string Runs = "runs";

    /// <summary>Document store Test, OneDrive connections and their callback (R1.40).</summary>
    public const string DocumentStore = "document-store";

    /// <summary>
    /// Check (R4.12): the Check button and the editor's live check as the user edits. Its own budget, counted with
    /// <see cref="NeuRailLimits.EditingRequestsPerMinute"/>, so checking never uses up the runs' budget.
    /// </summary>
    public const string Check = "check";

    /// <summary>The run-control commands of a paused run (R4.7): step, step into, continue, continue with edits and stop.</summary>
    public const string RunControl = "run-control";

    /// <summary>Reading a run's log and finding the active run (DEC-155): its own budget, so reconnecting never uses up the run commands'.</summary>
    public const string RunLog = "run-log";

    /// <summary>Project exports (R4.7): each one reads and scans every workflow of the project and writes an audit row.</summary>
    public const string Export = "export";

    /// <summary>
    /// Saves of a workflow, a project's details and its configuration: each writes an audit row that is never pruned
    /// (R4.10), so they are counted, with the editing limit.
    /// </summary>
    public const string Save = "save";

    /// <summary>Every policy.</summary>
    public static IReadOnlyList<string> All { get; } = [SignIn, Setup, CredentialTest, Account, Import, Runs, DocumentStore, Check, RunControl, RunLog, Export, Save];

    /// <summary>How many requests a minute a policy allows one user (or one address, for anonymous requests).</summary>
    /// <param name="policy">The policy name.</param>
    /// <param name="limits">The configured limits.</param>
    /// <returns>The permit limit; at least 1.</returns>
    public static int PermitsPerMinute(string policy, NeuRailLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return Math.Max(1, policy is Check or RunControl or RunLog or Save ? limits.EditingRequestsPerMinute : limits.SensitiveRequestsPerMinute);
    }

    /// <summary>
    /// What a request is counted under: the signed-in user's id, or the client address when nobody is signed in. The two
    /// kinds never collide: an address can't be made to look like a user id.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="policy">
    /// The policy. Sign-in and setup are the anonymous pages: they always count per address, so an account holder
    /// doesn't get a second budget for guessing at other accounts.
    /// </param>
    /// <returns>The partition key.</returns>
    public static string PartitionKey(HttpContext context, string? policy = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        return policy is not (SignIn or Setup)
            && context.User.Identity?.IsAuthenticated == true && context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } userId
            ? "user:" + userId
            : "address:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }

    /// <summary>The fixed one-minute window of a policy for a request.</summary>
    /// <param name="policy">The policy name.</param>
    /// <param name="context">The request.</param>
    /// <param name="limits">The configured limits.</param>
    /// <returns>The partition.</returns>
    internal static RateLimitPartition<string> Partition(string policy, HttpContext context, NeuRailLimits limits) =>
        RateLimitPartition.GetFixedWindowLimiter(
            PartitionKey(context, policy),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = PermitsPerMinute(policy, limits), Window = TimeSpan.FromMinutes(1) });
}
