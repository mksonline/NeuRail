namespace NeuRail.Web.Client.Api;

/// <summary>The workspace's artifact storage (Settings → Storage, DEC-092).</summary>
/// <param name="Items">Bytes by project, widget and kind, largest first.</param>
/// <param name="KeptBytes">The bytes of kept artifacts.</param>
/// <param name="TrashBytes">The bytes waiting in the trash, deleted after 7 days.</param>
/// <param name="QuotaBytes">The workspace's quota.</param>
public sealed record StorageUsageDto(IReadOnlyList<StorageUsageItemDto> Items, long KeptBytes, long TrashBytes, long QuotaBytes);

/// <summary>The kept artifacts of one kind made by one widget.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="ProjectName">The project's name.</param>
/// <param name="WorkflowId">The workflow.</param>
/// <param name="WidgetId">The widget's id.</param>
/// <param name="Widget">The widget's folder name (its label when the folder was made).</param>
/// <param name="Folder"><c>sources</c>, <c>inferences</c>, <c>renders</c> or <c>packages</c>.</param>
/// <param name="Kind">The kind, such as <c>parsed</c> or <c>preview</c>.</param>
/// <param name="Count">How many.</param>
/// <param name="Bytes">Their size.</param>
public sealed record StorageUsageItemDto(Guid ProjectId, string ProjectName, string WorkflowId, string WidgetId, string Widget, string Folder, string Kind, int Count, long Bytes);

/// <summary>What <i>Clear cache</i> clears for a project (DEC-092).</summary>
/// <param name="RendersOnly">Only renders (previews, media pieces), or every artifact; pinned ones stay either way.</param>
public sealed record ArtifactClearDto(bool RendersOnly);

/// <summary>What <i>Clear cache</i> moved to the trash.</summary>
/// <param name="Count">How many artifacts.</param>
/// <param name="Bytes">Their size.</param>
public sealed record ArtifactsClearedDto(int Count, long Bytes);
