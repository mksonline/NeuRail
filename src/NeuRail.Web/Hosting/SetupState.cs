using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Hosting;

/// <summary>Whether first-run setup is done, that is whether any account exists; remembered once it is.</summary>
/// <param name="scopes">Creates a scope to look at the database.</param>
internal sealed class SetupState(IServiceScopeFactory scopes)
{
    private volatile bool _complete;

    /// <summary>Returns whether an account exists.</summary>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns><see langword="true"/> once setup is done.</returns>
    public async ValueTask<bool> IsCompleteAsync(CancellationToken cancellationToken)
    {
        if (!_complete)
        {
            await using var scope = scopes.CreateAsyncScope();
            _complete = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.AnyAsync(cancellationToken).ConfigureAwait(false);
        }

        return _complete;
    }

    /// <summary>Records that setup created the first account.</summary>
    public void MarkComplete() => _complete = true;
}
