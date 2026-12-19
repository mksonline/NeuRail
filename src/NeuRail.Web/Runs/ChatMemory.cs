using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Memory (R2.7, P12): remembers a Chat tab message and its answer under the browser's conversation id, but only
/// when the user has Memory on as the answer arrives. With it off nothing is written, whatever the browser sends.
/// A conversation is its user's own: an id that belongs to another user, project or workspace is never touched.
/// </summary>
/// <param name="db">The database, scoped to the caller's workspace.</param>
/// <param name="preferences">The user's preferences.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs a turn that couldn't be remembered.</param>
internal sealed class ChatMemory(NeuRailDbContext db, UserPreferences preferences, TimeProvider time, ILogger<ChatMemory> logger)
{
    /// <summary>Passes the run's events on and, once they end, remembers the answered turn if Memory is on.</summary>
    /// <param name="user">The signed-in user.</param>
    /// <param name="projectId">The project that runs.</param>
    /// <param name="conversationId">The browser's conversation id.</param>
    /// <param name="question">The message.</param>
    /// <param name="events">The run's events.</param>
    /// <param name="cancellationToken">Stops passing events on.</param>
    /// <returns>The same events.</returns>
    public async IAsyncEnumerable<RunEvent> RememberAsync(
        ClaimsPrincipal user,
        Guid projectId,
        Guid conversationId,
        string question,
        IAsyncEnumerable<RunEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        (string WidgetId, Answer Answer)? answered = null;
        try
        {
            await foreach (var runEvent in events.WithCancellation(cancellationToken))
            {
                if (runEvent is ResultPublished { DataType: "answer", Value: Answer answer } published)
                {
                    answered = (published.WidgetId, answer);
                }

                yield return runEvent;
            }
        }
        finally
        {
            if (answered is { } turn)
            {
                await SaveAsync(user, projectId, conversationId, question, turn.WidgetId, turn.Answer);
            }
        }
    }

    /// <summary>Reads a conversation's stored turns.</summary>
    /// <param name="json">The stored JSON.</param>
    /// <returns>The turns; none when the JSON can't be read.</returns>
    internal static List<RememberedTurnDto> ReadTurns(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<RememberedTurnDto>>(json, JsonSerializerOptions.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task SaveAsync(ClaimsPrincipal user, Guid projectId, Guid conversationId, string question, string widgetId, Answer answer)
    {
        // The run may have been cancelled with the request, but an answer that arrived is still worth keeping.
        var cancellationToken = CancellationToken.None;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || conversationId == Guid.Empty || !(await preferences.GetAsync(user, cancellationToken)).RememberChats)
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        Conversation? row = null;
        try
        {
            // Across workspaces too, so an id that's taken anywhere is refused instead of failing the insert.
            row = await db.Conversations.IgnoreQueryFilters().FirstOrDefaultAsync(conversation => conversation.Id == conversationId, cancellationToken);
            if (row is not null && (row.UserId != userId || row.ProjectId != projectId || row.WorkspaceId != db.CurrentWorkspaceId))
            {
                return;
            }

            if (row is null)
            {
                row = new Conversation { Id = conversationId, ProjectId = projectId, UserId = userId, Title = Shorten(question, Conversation.MaxTitleLength), CreatedAt = now };
                db.Conversations.Add(row);
            }

            var turns = ReadTurns(row.Turns);
            turns.Add(new RememberedTurnDto(question, widgetId, answer with { Text = Shorten(answer.Text, Conversation.MaxAnswerLength) }, now));
            if (turns.Count > Conversation.MaxTurns)
            {
                turns.RemoveRange(0, turns.Count - Conversation.MaxTurns);
            }

            row.Turns = JsonSerializer.Serialize(turns, JsonSerializerOptions.Web);
            row.TurnCount = turns.Count;
            row.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            var excess = await db.Conversations.CountAsync(conversation => conversation.UserId == userId, cancellationToken) - Conversation.MaxPerUser;
            if (excess > 0)
            {
                var oldest = await db.Conversations.Where(conversation => conversation.UserId == userId)
                    .OrderBy(conversation => conversation.UpdatedAt).ThenBy(conversation => conversation.Id)
                    .Take(excess).Select(conversation => conversation.Id).ToListAsync(cancellationToken);
                await db.Conversations.Where(conversation => oldest.Contains(conversation.Id)).ExecuteDeleteAsync(cancellationToken);
            }
        }
        catch (DbUpdateException exception)
        {
            // The project was deleted while it ran, or the database is unavailable: the answer was still shown.
            if (row is not null)
            {
                db.Entry(row).State = EntityState.Detached;
            }

            ChatMemoryLog.NotRemembered(logger, exception, projectId);
        }
    }

    private static string Shorten(string text, int keep) => text.Length <= keep ? text : text[..(keep - 1)] + "…";
}

/// <summary>Log messages of <see cref="ChatMemory"/>.</summary>
internal static partial class ChatMemoryLog
{
    /// <summary>A chat turn couldn't be remembered.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">Why.</param>
    /// <param name="projectId">The project that ran.</param>
    [LoggerMessage(EventId = 3002, Level = LogLevel.Warning, Message = "A chat turn in project {ProjectId} couldn't be remembered")]
    public static partial void NotRemembered(ILogger logger, Exception exception, Guid projectId);
}
