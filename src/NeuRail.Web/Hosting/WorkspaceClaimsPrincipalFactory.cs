using System.Globalization;
using System.Security.Claims;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Hosting;

/// <summary>
/// Adds the user's workspace to the sign-in cookie, so every request knows its workspace without a query, and marks the
/// administrator (the account that set the server up).
/// </summary>
/// <param name="users">The user manager.</param>
/// <param name="options">The Identity options.</param>
internal sealed class WorkspaceClaimsPrincipalFactory(UserManager<NeuRailUser> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<NeuRailUser>(users, options)
{
    /// <summary>The claim that holds the workspace id.</summary>
    public const string WorkspaceClaim = "flowchemy:workspace"; // claim types keep the old Flowchemy name on purpose (DEC-061), like the cookie that carries them

    /// <summary>The claim that marks the server's administrator, who manages tools and sees the Environment page.</summary>
    public const string AdministratorClaim = "flowchemy:administrator";

    /// <summary>The authorization policy that needs <see cref="AdministratorClaim"/>.</summary>
    public const string AdministratorPolicy = "Administrator";

    /// <inheritdoc />
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(NeuRailUser user)
    {
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        identity.AddClaim(new Claim(WorkspaceClaim, user.WorkspaceId.ToString("D", CultureInfo.InvariantCulture)));
        if (user.IsAdministrator)
        {
            identity.AddClaim(new Claim(AdministratorClaim, "true"));
        }
        return identity;
    }
}
