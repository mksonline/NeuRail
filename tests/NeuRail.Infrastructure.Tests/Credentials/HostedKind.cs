using NeuRail.Infrastructure.Credentials;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// A data connection's kind with an address and an optional key, to check what <see cref="CredentialService"/> does for
/// any kind it stores. Since the vault (DEC-171) it stores no assistant's provider, so the real HTTP kinds can't stand here.
/// </summary>
internal sealed class HostedKind : ICredentialKind
{
    public const string KindId = "hosted";

    public string Id => KindId;

    public string Name => "Hosted";

    public bool IsAssistant => false;

    public IReadOnlyList<CredentialField> Fields { get; } =
    [
        new("baseUrl", "Base URL") { Required = true },
        new("apiKey", "API key") { Secret = true },
    ];

    public bool IsLocal(CredentialValues values) => false;

    public IEnumerable<CredentialProblem> Validate(CredentialValues values) =>
        values.Get("baseUrl") is { } url && !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? [new CredentialProblem("baseUrl", "Enter an http or https URL.")]
            : [];

    public IChatClient CreateChatClient(CredentialValues values) => throw new NotSupportedException();

    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed("Connected."));
}

/// <summary>A data connection's kind with no fields, on this computer.</summary>
internal sealed class PlainKind : ICredentialKind
{
    public const string KindId = "plain";

    public string Id => KindId;

    public string Name => "Plain";

    public bool IsAssistant => false;

    public IReadOnlyList<CredentialField> Fields { get; } = [];

    public bool IsLocal(CredentialValues values) => true;

    public IEnumerable<CredentialProblem> Validate(CredentialValues values) => [];

    public IChatClient CreateChatClient(CredentialValues values) => throw new NotSupportedException();

    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed("Connected."));
}
