using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.Api;

/// <summary>The SSE reader behind the run stream: events end at a blank line, and only data lines count.</summary>
public sealed class ServerSentEventsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<List<string>> ReadAsync(string text)
    {
        var events = new List<string>();
        await foreach (var data in ServerSentEvents.ReadAsync(new StringReader(text), Token))
        {
            events.Add(data);
        }

        return events;
    }

    [Fact]
    public async Task ReadAsync_EventsWithCommentsAndOtherFields_GivesTheirData()
    {
        var events = await ReadAsync(": keep-alive\n\nevent: message\ndata: one\nid: 7\n\ndata:two\n\n");

        Assert.Equal(["one", "two"], events);
    }

    [Fact]
    public async Task ReadAsync_SeveralDataLines_JoinsThemWithNewLines()
    {
        Assert.Equal(["first\nsecond"], await ReadAsync("data: first\ndata: second\n\n"));
    }

    [Fact]
    public async Task ReadAsync_StreamEndsWithoutABlankLine_StillGivesTheLastEvent()
    {
        Assert.Equal(["last"], await ReadAsync("data: last"));
    }

    [Fact]
    public async Task ReadAsync_NullReader_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
        {
            await foreach (var _ in ServerSentEvents.ReadAsync(null!, Token))
            {
            }
        });
    }
}
