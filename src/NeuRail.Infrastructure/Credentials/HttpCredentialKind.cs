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

    /// <summary>The most bytes of an answer to Test or of a list of models that are taken into memory, whatever the server sends.</summary>
    public const int MaxListBytes = 2_000_000;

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
    public virtual bool TakesTemperature => true;

    /// <inheritdoc />
    /// <remarks>The host of the base URL: the only place a kind of this base sends anything.</remarks>
    public string? HostOf(CredentialValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Uri.TryCreate(values.Get(BaseUrlField), UriKind.Absolute, out var url) && url.IdnHost.Length > 0 ? url.IdnHost.ToLowerInvariant() : null;
    }

    /// <inheritdoc />
    /// <remarks>Knows none unless the kind overrides it.</remarks>
    public virtual Task<IReadOnlyList<string>> ListModelsAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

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

        // A key pasted with a line break in it can't be sent, and the failure would say nothing useful.
        if (Fields.FirstOrDefault(field => field.Secret && values.Get(field.Id)?.Trim().Any(character => char.IsControl(character) || character > '~') == true) is { } broken)
        {
            return [new CredentialProblem(broken.Id, $"\"{broken.Label}\" holds a line break or a character that no key has. Copy it again.")];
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
    /// <remarks>Refuses unless the kind overrides it.</remarks>
    public virtual IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values) =>
        throw ICredentialKind.NoEmbeddings(Name);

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
    /// <param name="bounded">
    /// Whether an answer is taken into memory only up to <see cref="MaxListBytes"/>: for Test and for a list of models,
    /// which ask a server that somebody typed in just now.
    /// </param>
    /// <returns>The client.</returns>
    protected HttpClient CreateHttpClient(CredentialValues values, bool bounded = false)
    {
        // Relative paths need a base address that ends in "/"; add it to the text, since a URL without a path already gets one.
        var baseUrl = values.Get(BaseUrlField)!;
        var client = httpClients.CreateClient(OutboundRequestGuard.HttpClientName);
        client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
        if (bounded)
        {
            client.MaxResponseContentBufferSize = MaxListBytes;
        }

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
            { Kind: ProviderFailureKind.Busy } => CredentialTestResult.Failed(
                "The server is busy, or this key reached its limit for now.", "Wait a minute and press Test again, or check your plan with the provider."),
            { Kind: ProviderFailureKind.OutOfCredit } => CredentialTestResult.Failed("The account of this key has no credit left.", ProviderErrors.OutOfCreditRecommendation),
            { Kind: ProviderFailureKind.Rejected } rejected => CredentialTestResult.Failed(
                $"The server at {values.Get(BaseUrlField)} answered: {rejected.Detail}", "Check the base URL, and what the provider allows this key to do."),
            { Status: { } status } => CredentialTestResult.Failed(
                $"The server at {values.Get(BaseUrlField)} answered {status}.", "Check the base URL: it should point to the model server's API."),
            var failure => CredentialTestResult.Failed($"The server answered: {failure.Detail}", "Check the base URL, and that the server is up to date."),
        };
}
