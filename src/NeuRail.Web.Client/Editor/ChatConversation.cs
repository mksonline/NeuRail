using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The run panel's Chat tab conversation (R2.6): kept in the browser while the page is open, and forgotten when it
/// closes unless the user has Memory on (R2.7, P12), when the server remembers each answered turn under <see cref="Id"/>.
/// Each message is a run; the turns before it travel with it.
/// </summary>
public sealed class ChatConversation
{
    private readonly List<ChatEntry> _entries = [];

    /// <summary>The conversation id that each message carries; a new chat gets a new one.</summary>
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The messages and their answers, oldest first.</summary>
    public IReadOnlyList<ChatEntry> Entries => _entries;

    /// <summary>The answered turns to send with the next message, the most recent <see cref="Api.ChatRequestDto.MaxTurns"/>.</summary>
    public IReadOnlyList<ChatTurn> History =>
    [
        .. _entries.Where(entry => entry.Answer is not null)
            .TakeLast(Api.ChatRequestDto.MaxTurns)
            .Select(entry => new ChatTurn(Cut(entry.Question), Cut(entry.Answer!.Text))),
    ];

    /// <summary>Adds a message's outcome.</summary>
    /// <param name="entry">The message with its answer or error.</param>
    public void Add(ChatEntry entry) => _entries.Add(entry);

    /// <summary>Starts a new chat, with a new id.</summary>
    public void Clear()
    {
        _entries.Clear();
        Id = Guid.NewGuid();
    }

    /// <summary>Reopens a remembered chat (R2.7): its id, so new turns join it, and its turns.</summary>
    /// <param name="id">The remembered conversation's id.</param>
    /// <param name="entries">Its turns, oldest first.</param>
    public void Restore(Guid id, IEnumerable<ChatEntry> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        Id = id;
    }

    private static string Cut(string text) => text.Length <= Api.ChatRequestDto.MaxTurnLength ? text : text[..Api.ChatRequestDto.MaxTurnLength];
}

/// <summary>A message of the Chat tab and what came back.</summary>
/// <param name="Question">The message.</param>
/// <param name="WidgetId">The Chat widget that answered; <see langword="null"/> when none did.</param>
/// <param name="Answer">The answer; <see langword="null"/> when the run failed.</param>
/// <param name="Error">Why there is no answer.</param>
public sealed record ChatEntry(string Question, string? WidgetId, Answer? Answer, string? Error);
