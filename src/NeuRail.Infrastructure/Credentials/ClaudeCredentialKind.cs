using Anthropic;
using Anthropic.Core;
using Anthropic.Models.Models;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Claude, through Anthropic's own .NET library (R7.1, DEC-137). This is the one class that sets the library up, so what
/// it may read is decided here: always the credential's own key and address, over the guarded HTTP client.
/// </summary>
/// <remarks>
/// Left alone, the library fills what isn't set from the server's environment: <c>ANTHROPIC_API_KEY</c>,
/// <c>ANTHROPIC_AUTH_TOKEN</c>, <c>ANTHROPIC_BASE_URL</c>, a command line sign-in, <c>ANTHROPIC_CUSTOM_HEADERS</c> and
/// tracing settings. A workspace would then spend someone else's key, so every one of them is set or removed
/// (<see cref="CreateClient"/>, <see cref="ClaudeRequestHandler"/>).
/// </remarks>
/// <param name="httpClients">Creates the guarded HTTP clients.</param>
/// <param name="guard">Checks the base URL.</param>
/// <param name="timeProvider">The clock for the Test timeout.</param>
internal sealed class ClaudeCredentialKind(IHttpClientFactory httpClients, OutboundRequestGuard guard, TimeProvider timeProvider)
    : HttpCredentialKind(httpClients, guard, timeProvider)
{
    /// <summary>The kind id.</summary>
    public const string KindId = "claude";

    /// <summary>The id of the API key field.</summary>
    public const string ApiKeyField = "apiKey";

    /// <summary>Anthropic's own address.</summary>
    public const string DefaultBaseUrl = "https://api.anthropic.com";

    /// <inheritdoc />
    public override string Id => KindId;

    /// <inheritdoc />
    public override string Name => "Claude (Anthropic)";

    /// <inheritdoc />
    public override IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(BaseUrlField, "Base URL")
        {
            Required = true,
            Placeholder = DefaultBaseUrl,
            DefaultValue = DefaultBaseUrl,
            Description = "Anthropic's own address, without /v1. Change it only for a gateway in front of Claude. A gateway on your own computer or network counts as local, so Confidential content may go through it.",
        },
        new(ApiKeyField, "API key")
        {
            Secret = true,
            Required = true,
            Description = "Create one in the Claude Console. What you send goes to Anthropic, under the terms of the account the key belongs to.",
        },
    ];

    /// <inheritdoc />
    /// <remarks>Claude refuses a request with a temperature, so <see cref="ClaudeChatClient"/> never sends one.</remarks>
    public override bool TakesTemperature => false;

    /// <inheritdoc />
    public override IChatClient CreateChatClient(CredentialValues values) => new ClaudeChatClient(CreateClient(values));

    /// <inheritdoc />
    /// <remarks>The first page of the models the key may use.</remarks>
    public override async Task<IReadOnlyList<string>> ListModelsAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = CreateClient(values, maxRetries: 0, bounded: true);
        var page = await client.Models.List(new ModelListParams { Limit = 100 }, cancellationToken).ConfigureAwait(false);
        return [.. page.Items.Select(model => model.ID)];
    }

    /// <inheritdoc />
    /// <remarks>Lists one model: it costs nothing and is refused without a working key.</remarks>
    protected override async Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        // The Test button answers for itself, so it doesn't wait for the library's retries.
        using var client = CreateClient(values, maxRetries: 0, bounded: true);
        await client.Models.List(new ModelListParams { Limit = 1 }, cancellationToken).ConfigureAwait(false);
        return CredentialTestResult.Passed("Connected: Claude accepts the API key.");
    }

    private AnthropicClient CreateClient(CredentialValues values, int? maxRetries = null, bool bounded = false)
    {
        // An empty key would send the library looking for one on the server.
        var key = values.Get(ApiKeyField)?.Trim() is { Length: > 0 } own
            ? own
            : throw new WidgetException("This Claude assistant has no API key.", "Add the key under Credentials, then pick that credential on the assistant.");
        return new AnthropicClient
        {
            ApiKey = key,
            BaseUrl = BaseUrl(values).ToString().TrimEnd('/'),
            HttpClient = CreateHttpClient(values, bounded),
            Handlers = [new ClaudeRequestHandler(key, bounded ? MaxListBytes : null)],
            MaxRetries = maxRetries,
            OpenTelemetry = new OpenTelemetryOptions { Traces = new() { Enabled = false } },
        };
    }
}
