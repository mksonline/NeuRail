using System.Globalization;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// Settings → Storage (DEC-092, spec §8): the workspace's kept artifacts by project, widget and kind against the quota,
/// and <i>Clear cache</i> per project, for renders only or everything.
/// </summary>
public sealed partial class Storage
{
    private StorageUsageDto? Usage { get; set; }

    private string? Message { get; set; }

    private double Percent => Usage is { QuotaBytes: > 0 } usage ? Math.Min(100, 100.0 * usage.KeptBytes / usage.QuotaBytes) : 0;

    private IEnumerable<(Guid Id, string Name, long Bytes, IReadOnlyList<StorageUsageItemDto> Items)> Projects => (Usage?.Items ?? [])
        .GroupBy(item => (item.ProjectId, item.ProjectName))
        .Select(project => (project.Key.ProjectId, project.Key.ProjectName, project.Sum(item => item.Bytes), (IReadOnlyList<StorageUsageItemDto>)[.. project]))
        .OrderByDescending(project => project.Item3);

    /// <summary>A size in bytes as people read it: B, KB, MB or GB.</summary>
    /// <param name="bytes">The size.</param>
    /// <returns>The text, such as <c>2.5 MB</c>.</returns>
    public static string ReadableSize(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.##} GB"),
    };

    /// <inheritdoc />
    protected override async Task LoadAsync() => Usage = await Api.GetStorageAsync(PageToken);

    private Task ClearAsync(Guid projectId, bool rendersOnly) => RunAsync(async () =>
    {
        var cleared = await Api.ClearArtifactsAsync(projectId, rendersOnly, PageToken);
        Message = cleared.Count == 0
            ? "Nothing to clear."
            : $"Cleared {cleared.Count} {(cleared.Count == 1 ? "artifact" : "artifacts")} ({ReadableSize(cleared.Bytes)}). The next run makes again what it needs.";
        Usage = await Api.GetStorageAsync(PageToken);
    });
}
