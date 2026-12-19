namespace NeuRail.Web.Client.Api;

/// <summary>A file uploaded to a project.</summary>
/// <param name="Id">The file id.</param>
/// <param name="FileName">The name it was uploaded with.</param>
/// <param name="Length">The size in bytes.</param>
/// <param name="CreatedAt">When it was uploaded (UTC).</param>
public sealed record StoredFileDto(Guid Id, string FileName, long Length, DateTime CreatedAt);
