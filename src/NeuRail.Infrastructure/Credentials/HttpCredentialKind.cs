using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// The base of credential kinds that reach a model server over HTTP at a user-supplied base URL: it checks the URL with
/// the outbound request guard, creates guarded HTTP clients, and turns connection failures into Test results.
/// </summary>
/// <remarks>
/// Overriders: include a field with the id <see cref="BaseUrlField"/>, make every call through
/// <see cref="CreateHttpClient"/>, and check the server in <see cref="ProbeAsync"/>.
/// </remarks>
/// <param name="httpClients">Creates the guarded HTTP clients.</param>
/// <param name="guard">Checks the base URL.</param>
/// <param name="timeProvider">The clock for the Test timeout.</param>
internal abstract class HttpCredentialKind(IHttpClientFactory httpClients, OutboundRequestGuard guard, TimeProvider timeProvider) : ICredentialKind
{
    /// <summary>The id of the base URL field.</summary>
    public const string BaseUrlField = "baseUrl";

    /// <summary>How long the Test button waits for the server.</summary>
    public static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    public abstract string Id { get; }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract IReadOnlyList<CredentialField> Fields { get; }

    /// <inheritdoc />
    /// <remarks>
    /// Local when the base URL is <c>localhost</c>, a loopback or private address, or an endpoint the administrator
    /// listed as private (<see cref="OutboundRequestGuard.IsLocalUrl"/>). The same rule for every kind: a kind can't
    /// declare itself local.
    /// </remarks>
    public bool IsLocal(CredentialValues values) =>
        Uri.TryCreate(values.Get(BaseUrlField), UriKind.Absolute, out var url) && guard.IsLocalUrl(url);

    /// <inheritdoc />
    /// <remarks>
    /// Besides the outbound request guard's rules, a secret is never sent over plain http to a server that isn't on this
    /// computer or a private network, where anyone on the way could read it; the same rule as for <c>$api:</c> keys.
    /// </remarks>
    public IEnumerable<CredentialProblem> Validate(CredentialValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!guard.TryCheckUrl(values.Get(BaseUrlField), out var url, out var problem))
        {
            return [new CredentialProblem(BaseUrlField, problem)];
        }

        var hasSecret = Fields.Any(field => field.Secret && !string.IsNullOrEmpty(values.Get(field.Id)));
        return hasSecret && url.Scheme == Uri.UriSchemeHttp && !IsLocal(values)
            ? [new CredentialProblem(
                BaseUrlField,
                $"Use an https address: {Name} would send the secret over plain http to {url.IdnHost}, where anyone on the way could read it. Plain http is allowed only for this computer or a private network address.")]
            : [];
    }

    /// <inheritdoc />
    public abstract IChatClient CreateChatClient(CredentialValues values);

    /// <inheritdoc />
    public abstract IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values);

    /// <inheritdoc />
    public async Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(TestTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await ProbeAsync(values, linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (ConnectionProblem(exception, values, cancellationToken) is { } problem)
        {
            return problem;
        }
    }

    /// <summary>Checks that the server answers, through <see cref="CreateHttpClient"/>.</summary>
    /// <param name="values">The credential's values.</param>
    /// <param name="cancellationToken">Cancels the check, including after <see cref="TestTimeout"/>.</param>
    /// <returns>Whether the server answered as expected.</returns>
    protected abstract Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken);

    /// <summary>Creates a guarded HTTP client whose base address is the credential's base URL.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The client.</returns>
    protected HttpClient CreateHttpClient(CredentialValues values)
    {
        // Relative paths need a base address that ends in "/"; add it to the text, since a URL without a path already gets one.
        var baseUrl = values.Get(BaseUrlField)!;
        var client = httpClients.CreateClient(OutboundRequestGuard.HttpClientName);
        client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
        return client;
    }

    /// <summary>The credential's base URL without a trailing slash.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The base URL.</returns>
    protected static Uri BaseUrl(CredentialValues values) => new(values.Get(BaseUrlField)!.TrimEnd('/'));

    private CredentialTestResult? ConnectionProblem(Exception exception, CredentialValues values, CancellationToken cancellationToken) =>
        ProviderErrors.Classify(exception, cancellationToken) switch
        {
            // An answer that isn't JSON comes from another kind of server, such as a web page at that address.
            null when exception is System.Text.Json.JsonException => CredentialTestResult.Failed(
                $"The server at {values.Get(BaseUrlField)} sent an answer NeuRail couldn't read.", $"Check that the base URL points to a {Name} server and not to another kind of server."),
            null => null,
            { Kind: ProviderFailureKind.Blocked } blocked => CredentialTestResult.Failed(blocked.Detail!, ProviderErrors.BlockedRecommendation),
            { Kind: ProviderFailureKind.Unreachable } => CredentialTestResult.Failed(
                $"Couldn't reach {values.Get(BaseUrlField)}.", "Check that the server is running and that the base URL is right."),
            { Kind: ProviderFailureKind.TimedOut } => CredentialTestResult.Failed(
                $"The server didn't answer within {TestTimeout.TotalSeconds} seconds.", "Check the base URL, and that the server isn't overloaded."),
            { Kind: ProviderFailureKind.Refused } => CredentialTestResult.Failed(
                "The server refused the credential.", "Check the API key, or create a new one with the provider."),
            { Status: { } status } => CredentialTestResult.Failed(
                $"The server at {values.Get(BaseUrlField)} answered {status}.", "Check the base URL: it should point to the model server's API."),
            var failure => CredentialTestResult.Failed($"The server answered: {failure.Detail}", "Check the base URL, and that the server is up to date."),
        };
}
