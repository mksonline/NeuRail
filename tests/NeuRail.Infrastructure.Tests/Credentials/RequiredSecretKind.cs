using NeuRail.Infrastructure.Credentials;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>A credential kind with a destination setting, a setting that keeps secrets and a required secret.</summary>
internal sealed class RequiredSecretKind : ICredentialKind
{
    public const string KindId = "required-secret";

    public string Id => KindId;

    public string Name => "Required secret";

    public bool IsAssistant => false;

    public IReadOnlyList<CredentialField> Fields { get; } =
    [
        new("endpoint", "Endpoint") { Required = true },
        new("label", "Label") { KeepsSecretsOnChange = true },
        new("token", "Token") { Secret = true, Required = true },
    ];

    public bool IsLocal(CredentialValues values) => false;

    public IEnumerable<CredentialProblem> Validate(CredentialValues values) => [];

    public IChatClient CreateChatClient(CredentialValues values) => throw new NotSupportedException();

    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed($"token={values.Get("token")}"));
}
