using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.TestKit;

/// <summary>A model of its own for each credential, so a test can tell a lead from its helpers (R7.10) by what each was sent.</summary>
/// <param name="models">The models, by credential name.</param>
public sealed class ModelsByCredential(IReadOnlyDictionary<string, IChatClient> models) : IChatClientProvider
{
    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => models.TryGetValue(credential.Name, out var model)
        ? Task.FromResult(model)
        : throw new WidgetException($"The credential \"{credential.Name}\" doesn't exist.", "Pick another.");
}
