using System.Runtime.CompilerServices;
using System.Text;

namespace NeuRail.Web.Client.Api;

/// <summary>Reads a <c>text/event-stream</c> body: the data of each event, its <c>data:</c> lines joined by line breaks.</summary>
public static class ServerSentEvents
{
    /// <summary>Reads events until the stream ends.</summary>
    /// <param name="reader">The response body.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>Each event's data; events without data are skipped.</returns>
    public static async IAsyncEnumerable<string> ReadAsync(TextReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var data = new StringBuilder();
        var hasData = false;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                if (hasData)
                {
                    yield return data.ToString();
                }

                data.Clear();
                hasData = false;
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (hasData)
                {
                    data.Append('\n');
                }

                data.Append(line.AsSpan(line.StartsWith("data: ", StringComparison.Ordinal) ? 6 : 5));
                hasData = true;
            }
        }

        if (hasData)
        {
            yield return data.ToString();
        }
    }
}
