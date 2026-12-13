using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Credentials;
using Flowchemy.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Web.Hosting;

/// <summary>First-run setup: creates the admin account, its workspace and the built-in Echo credential, then signs in.</summary>
/// <param name="db">The database.</param>
/// <param name="users">Creates the account with the password rules.</param>
/// <param name="signIn">Signs the new admin in.</param>
/// <param name="state">Remembers that setup is done.</param>
/// <param name="audit">Records the setup.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class SetupService(
    FlowchemyDbContext db, UserManager<FlowchemyUser> users, SignInManager<FlowchemyUser> signIn, SetupState state, AuditLog audit, TimeProvider timeProvider)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Creates the admin unless an account exists already.</summary>
    /// <param name="email">The admin's email, also the sign-in name until they choose a user name (Q17).</param>
    /// <param name="password">The password; the Identity rules apply (12 characters or more).</param>
    /// <param name="ipAddress">The client address, for the audit log.</param>
    /// <param name="cancellationToken">Cancels the setup.</param>
    /// <returns>Success, or why the account couldn't be created.</returns>
    public async Task<IdentityResult> CreateAdminAsync(string email, string password, string? ipAddress, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await db.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                return IdentityResult.Failed(new IdentityError { Code = "SetupDone", Description = "Flowchemy is already set up; sign in instead." });
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var workspace = new Workspace { Id = Guid.NewGuid(), Name = "My workspace", CreatedAt = now };
            db.Workspaces.Add(workspace);
            // Unconfirmed: nothing proves the address until a code reaches it from Profile (DEC-037).
            var user = new FlowchemyUser { UserName = email, Email = email, EmailConfirmed = false, WorkspaceId = workspace.Id, IsAdministrator = true };
            var result = await users.CreateAsync(user, password).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                db.ChangeTracker.Clear();
                return result;
            }

            db.Credentials.Add(new Credential
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                Name = CredentialService.EchoCredentialName,
                Kind = "echo",
                CreatedAt = now,
                UpdatedAt = now,
            });
            await audit.WriteAsync(new AuditEntry(AuditEventTypes.SetupCompleted, user.Id, workspace.Id, email, ipAddress), cancellationToken).ConfigureAwait(false);
            state.MarkComplete();
            await signIn.SignInAsync(user, isPersistent: false).ConfigureAwait(false);
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }
}
