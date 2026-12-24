using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>A run whose stream a test reads event by event, while it steps the run or answers it.</summary>
internal sealed class LiveRun : IAsyncDisposable
{
    private readonly HttpResponseMessage _response;
    private readonly StreamReader _reader;
    private readonly IAsyncEnumerator<string> _events;

    private LiveRun(HttpResponseMessage response, StreamReader reader, CancellationToken cancellationToken)
    {
        _response = response;
        _reader = reader;
        _events = ServerSentEvents.ReadAsync(reader, cancellationToken).GetAsyncEnumerator(cancellationToken);
    }

    /// <summary>The run's id.</summary>
    public string RunId { get; private set; } = string.Empty;

    /// <summary>Every event read so far.</summary>
    public List<RunEvent> Seen { get; } = [];

    /// <summary>Starts a run and reads up to its first event.</summary>
    public static async Task<LiveRun> StartAsync(HttpClient client, string path, RunRequestDto input, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(input) };
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var run = new LiveRun(response, new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken)), cancellationToken);
        run.RunId = (await run.NextAsync<RunStarted>()).RunId;
        return run;
    }

    /// <summary>Reads on to the next event of type <typeparamref name="T"/>.</summary>
    public async Task<T> NextAsync<T>()
        where T : RunEvent
    {
        while (await _events.MoveNextAsync())
        {
            var runEvent = JsonSerializer.Deserialize<RunEvent>(_events.Current, JsonSerializerOptions.Web)!;
            Seen.Add(runEvent);
            if (runEvent is T found)
            {
                return found;
            }
        }

        throw new InvalidOperationException($"The stream ended before a {typeof(T).Name}: {string.Join(", ", Seen)}");
    }

    /// <summary>Reads the stream to its end, so the server has finished the request.</summary>
    public async Task EndAsync()
    {
        while (await _events.MoveNextAsync())
        {
            Seen.Add(JsonSerializer.Deserialize<RunEvent>(_events.Current, JsonSerializerOptions.Web)!);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _events.DisposeAsync();
        _reader.Dispose();
        _response.Dispose();
    }
}
