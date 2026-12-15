using NeuRail.Core.Data;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>Remembered chats (R2.7): stored conversations and the deletes sent.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The remembered chats, newest first.</summary>
    public List<ConversationDto> Conversations { get; } = [];

    /// <summary>Adds a remembered chat of a project with one answered turn per question.</summary>
    /// <param name="projectId">The project.</param>
    /// <param name="questions">The questions; each is answered "Answer to …".</param>
    /// <returns>The chat.</returns>
    public ConversationDto AddConversation(Guid projectId, params string[] questions)
    {
        var turns = questions.Select(question => new RememberedTurnDto(question, "chat", new Answer("Answer to " + question, []), new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc))).ToList();
        var conversation = new ConversationDto(Guid.NewGuid(), projectId, questions[0], turns);
        Conversations.Add(conversation);
        return conversation;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationSummaryDto>> GetConversationsAsync(Guid? projectId, CancellationToken cancellationToken)
    {
        Record($"GetConversations {projectId}", cancellationToken);
        return Task.FromResult<IReadOnlyList<ConversationSummaryDto>>(
        [
            .. Conversations.Where(conversation => projectId is null || conversation.ProjectId == projectId)
                .Select(conversation => new ConversationSummaryDto(
                    conversation.Id,
                    conversation.ProjectId,
                    Projects.FirstOrDefault(project => project.Id == conversation.ProjectId)?.Name ?? "Project",
                    conversation.Title,
                    conversation.Turns.Count,
                    conversation.Turns.Count == 0 ? DateTime.UnixEpoch : conversation.Turns[^1].At)),
        ]);
    }

    /// <inheritdoc />
    public Task<ConversationDto> GetConversationAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"GetConversation {id}", cancellationToken);
        return Conversations.FirstOrDefault(conversation => conversation.Id == id) is { } found ? Task.FromResult(found) : throw NotFound();
    }

    /// <inheritdoc />
    public Task DeleteConversationAsync(Guid id, CancellationToken cancellationToken)
    {
        Record($"DeleteConversation {id}", cancellationToken);
        Conversations.RemoveAll(conversation => conversation.Id == id);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteConversationsAsync(CancellationToken cancellationToken)
    {
        Record("DeleteConversations", cancellationToken);
        Conversations.Clear();
        return Task.CompletedTask;
    }
}
