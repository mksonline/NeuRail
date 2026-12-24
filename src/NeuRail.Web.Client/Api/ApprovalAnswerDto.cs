namespace NeuRail.Web.Client.Api;

/// <summary>The answer to a widget that asks before it acts (R7.7). It counts for the one question in the address.</summary>
/// <param name="Allow">Whether the widget may do it. Left out is an error, never a yes.</param>
public sealed record ApprovalAnswerDto(bool? Allow);
