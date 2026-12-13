namespace Flowchemy.Web.Client.Api;

/// <summary>The answer to deleting the runs older than a date.</summary>
/// <param name="Deleted">How many runs were deleted.</param>
public sealed record RunsDeletedDto(int Deleted);
