using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Network;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// A voice from any server with the OpenAI speech API (<c>POST {base}/audio/speech</c>), hosted or at a local address
/// (M13.2 plan §12 D2): Female and Male map to <c>nova</c> and <c>onyx</c>; the answer is a WAV, at most
/// <see cref="WavAudio.MaxBytes"/>. Calls go through the outbound request guard; the API key never reaches a log or a
/// message. The API gives no word timings, so they are estimated (D3).
/// </summary>
public sealed class OpenAiCompatibleSpeechEngine : ISpeechEngine
{
    /// <summary>The speech model asked for.</summary>
    public const string Model = "tts-1";

    private readonly IHttpClientFactory _httpClients;
    private readonly CredentialValues _values;

    /// <summary>Creates the engine for an opened credential.</summary>
    /// <param name="httpClients">Creates the guarded HTTP clients.</param>
    /// <param name="values">The credential's values.</param>
    /// <param name="name">The credential's name.</param>
    /// <param name="isLocal">Whether its base URL is on this computer or the private network.</param>
    public OpenAiCompatibleSpeechEngine(IHttpClientFactory httpClients, CredentialValues values, string name, bool isLocal)
    {
        _httpClients = httpClients;
        _values = values;
        Name = name;
        IsLocal = isLocal;
    }

    /// <summary>The voices: any language, the server decides.</summary>
    public static IReadOnlyList<SpeechVoice> Voices { get; } =
    [
        new("nova", "nova", VoiceGender.Female, "*", IsLocal: false),
        new("onyx", "onyx", VoiceGender.Male, "*", IsLocal: false),
    ];

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool IsLocal { get; }

    /// <inheritdoc />
    public Task<IReadOnlyList<SpeechVoice>> ListVoicesAsync(CancellationToken cancellationToken) => Task.FromResult(Voices);

    /// <inheritdoc />
    public async Task<SpeechClip> SynthesizeAsync(SpeechRequest request, Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(wav);
        using var message = Request(request);
        var client = _httpClients.CreateClient(OutboundRequestGuard.HttpClientName);
        var baseUrl = _values.Get(HttpCredentialKind.BaseUrlField)!;
        client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ProviderErrors.Classify(exception, cancellationToken) is { } failure)
        {
            throw ProviderErrors.Describe(failure, Name, Model);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw Refused(response.StatusCode);
            }

            var bytes = await ReadCappedAsync(response, cancellationToken).ConfigureAwait(false);
            var audio = WavAudio.Read(bytes);
            await wav.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            return new SpeechClip(audio.Duration, audio.SampleRate, audio.Channels, WordTimings.Estimate(request.Text, audio.Duration), WordTimingSource.Estimated);
        }
    }

    /// <summary>The request: the text in the JSON body, the key in the Authorization header.</summary>
    /// <param name="request">What to say.</param>
    /// <returns>The HTTP request.</returns>
    /// <exception cref="WidgetException">The text is too long or the voice unknown.</exception>
    internal HttpRequestMessage Request(SpeechRequest request)
    {
        if (request.Text.Length > SpeechRequest.MaxTextLength)
        {
            throw new WidgetException($"The text to say is longer than {SpeechRequest.MaxTextLength} characters.", "Split it into shorter beats.");
        }

        var voice = Voices.FirstOrDefault(item => item.Id == request.VoiceId)
            ?? throw new WidgetException($"\"{Name}\" has no voice \"{request.VoiceId}\".", "Choose Female or Male.");
        var message = new HttpRequestMessage(HttpMethod.Post, new Uri("audio/speech", UriKind.Relative))
        {
            Content = JsonContent.Create(new JsonObject
            {
                ["model"] = Model,
                ["input"] = request.Text,
                ["voice"] = voice.Id,
                ["response_format"] = "wav",
                ["speed"] = Math.Round(Math.Clamp(request.Rate, 0.25, 4), 3),
            }),
        };
        if (_values.Get(OpenAICompatibleCredentialKind.ApiKeyField) is { Length: > 0 } key)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return message;
    }

    private WidgetException Refused(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new WidgetException($"\"{Name}\" refused the API key for speech.", "Check the credential's API key under Credentials."),
        HttpStatusCode.NotFound =>
            new WidgetException($"\"{Name}\" has no speech endpoint (audio/speech).", "Choose a credential whose server offers the OpenAI speech API, or Local."),
        HttpStatusCode.TooManyRequests =>
            new WidgetException($"\"{Name}\" is rate limiting speech requests.", "Wait a minute and run again."),
        _ => new WidgetException($"\"{Name}\" answered {(int)status} to a speech request.", "Check the server, or choose Local as the Voice source."),
    };

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > WavAudio.MaxBytes)
        {
            throw new WidgetException("The speech server sent a clip larger than 160 MB.", "Split long notes into shorter beats.");
        }

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length > WavAudio.MaxBytes)
            {
                throw new WidgetException("The speech server sent a clip larger than 160 MB.", "Split long notes into shorter beats.");
            }
        }

        return copy.ToArray();
    }
}
