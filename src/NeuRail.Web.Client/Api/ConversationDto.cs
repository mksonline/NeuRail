using NeuRail.Core.Data;

namespace NeuRail.Web.Client.Api;

/// <summary>A remembered chat in Settings → Remembered chats (R2.7).</summary>
/// <param name="Id">The conversation id.</param>
/// <param name="ProjectId">The project it belongs to.</param>
/// <param name="ProjectName">The project's name.</param>
/// <param name="Title">The first question, shortened.</param>
/// <param name="TurnCount">How many turns it holds.</param>
/// <param name="UpdatedAt">When the latest turn was remembered (UTC).</param>
public sealed record ConversationSummaryDto(Guid Id, Guid ProjectId, string ProjectName, string Title, int TurnCount, DateTime UpdatedAt);

/// <summary>A remembered chat with its turns (R2.7).</summary>
/// <param name="Id">The conversation id.</param>
/// <param name="ProjectId">The project it belongs to.</param>
/// <param name="Title">The first question, shortened.</param>
/// <param name="Turns">The turns, oldest first.</param>
public sealed record ConversationDto(Guid Id, Guid ProjectId, string Title, IReadOnlyList<RememberedTurnDto> Turns);

/// <summary>A remembered question and its answer.</summary>
/// <param name="Question">The question.</param>
/// <param name="WidgetId">The Chat widget that answered.</param>
/// <param name="Answer">The answer with its citations.</param>
/// <param name="At">When it was answered (UTC).</param>
public sealed record RememberedTurnDto(string Question, string? WidgetId, Answer Answer, DateTime At);
