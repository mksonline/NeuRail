namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A remembered Chat tab conversation (R2.7, P12): kept only while its user has Memory on, for that user alone, and
/// deleted with its project or its user. It is never exported.
/// </summary>
public sealed class Conversation : IWorkspaceOwned
{
    /// <summary>The longest title; the first question, shortened.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The most turns a conversation keeps; the oldest go first.</summary>
    public const int MaxTurns = 100;

    /// <summary>The most conversations a user keeps; the least recently used go first.</summary>
    public const int MaxPerUser = 200;

    /// <summary>The longest answer text a turn keeps.</summary>
    public const int MaxAnswerLength = 20_000;

    /// <summary>The conversation id, chosen by the browser when the conversation starts.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project the conversation belongs to; deleting the project deletes it.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The user who chatted; nobody else sees it, and deleting the account deletes it.</summary>
    public required string UserId { get; set; }

    /// <summary>The first question, shortened.</summary>
    public required string Title { get; set; }

    /// <summary>When the first turn was remembered (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the latest turn was remembered (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>How many turns <see cref="Turns"/> holds.</summary>
    public int TurnCount { get; set; }

    /// <summary>The turns as a JSON array, oldest first: each question, its answer with citations, and when.</summary>
    public string Turns { get; set; } = "[]";
}
