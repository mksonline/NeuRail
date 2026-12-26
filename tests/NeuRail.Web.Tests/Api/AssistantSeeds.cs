using System.Net;
using System.Net.Http.Json;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>Assistants for tests, added through the API as a person would: the key in the vault first, then the assistant that names it.</summary>
internal static class AssistantSeeds
{
    /// <summary>The address of the made-up OpenAI-compatible server.</summary>
    public const string OpenAiUrl = "https://api.example.test/v1";

    /// <summary>The address of Claude.</summary>
    public const string ClaudeUrl = "https://api.anthropic.com";

    /// <summary>An Echo assistant to send.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The request body.</returns>
    public static AssistantInputDto Echo(string name) => new(name, null, "echo", null, null, null);

    /// <summary>An assistant of a provider at an address, to send.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="provider">The provider's kind id.</param>
    /// <param name="baseUrl">Its address.</param>
    /// <param name="credential">The vault credential it names, if any.</param>
    /// <param name="models">The models it offers.</param>
    /// <returns>The request body.</returns>
    public static AssistantInputDto At(string name, string provider, string baseUrl, string? credential, params string[] models) =>
        new(name, null, provider, new Dictionary<string, string> { ["baseUrl"] = baseUrl }, credential, models);

    /// <summary>The name of the vault credential the helpers here give an assistant.</summary>
    /// <param name="assistant">The assistant's name.</param>
    /// <returns>A valid reference name.</returns>
    public static string KeyOf(string assistant) => new string([.. assistant.Select(character => char.IsAsciiLetterOrDigit(character) ? character : '_')]) + "_key";

    /// <summary>Adds an Echo assistant.</summary>
    public static Task<HttpResponseMessage> EchoAsync(HttpClient client, string name, CancellationToken cancellationToken) =>
        client.PostAsJsonAsync("api/v1/assistants", Echo(name), cancellationToken);

    /// <summary>Adds an OpenAI-compatible assistant, with its key in the vault bound to the address's host when it has one.</summary>
    public static Task<HttpResponseMessage> OpenAiAsync(HttpClient client, string name, string? apiKey, CancellationToken cancellationToken, string baseUrl = OpenAiUrl, Func<AssistantInputDto, AssistantInputDto>? shape = null) =>
        WithKeyAsync(client, name, "openai-compatible", baseUrl, apiKey, shape, cancellationToken);

    /// <summary>Adds a Claude assistant, with its key in the vault bound to the address's host.</summary>
    public static Task<HttpResponseMessage> ClaudeAsync(HttpClient client, string name, CancellationToken cancellationToken, string baseUrl = ClaudeUrl, string apiKey = "made-up-key", Func<AssistantInputDto, AssistantInputDto>? shape = null) =>
        WithKeyAsync(client, name, "claude", baseUrl, apiKey, shape, cancellationToken);

    /// <summary>Adds a vault credential bound to hosts.</summary>
    public static Task<HttpResponseMessage> KeyAsync(HttpClient client, string name, string value, string hosts, CancellationToken cancellationToken) =>
        client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto(name, null, value, hosts), cancellationToken);

    private static async Task<HttpResponseMessage> WithKeyAsync(HttpClient client, string name, string provider, string baseUrl, string? apiKey, Func<AssistantInputDto, AssistantInputDto>? shape, CancellationToken cancellationToken)
    {
        string? credential = null;
        if (apiKey is not null)
        {
            credential = KeyOf(name);
            var key = await KeyAsync(client, credential, apiKey, new Uri(baseUrl).Host, cancellationToken);
            if (key.StatusCode != HttpStatusCode.Created)
            {
                return key;
            }
        }

        var input = At(name, provider, baseUrl, credential);
        return await client.PostAsJsonAsync("api/v1/assistants", shape?.Invoke(input) ?? input, cancellationToken);
    }
}
