using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>The storage calls of the fake API (DEC-092): kept artifacts held in memory.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The kept artifacts by project, widget and kind.</summary>
    public List<StorageUsageItemDto> StorageItems { get; } = [];

    /// <summary>The bytes in the trash.</summary>
    public long TrashBytes { get; set; }

    /// <summary>The workspace quota in bytes.</summary>
    public long QuotaBytes { get; set; } = 10L * 1024 * 1024 * 1024;

    /// <inheritdoc />
    public Task<StorageUsageDto> GetStorageAsync(CancellationToken cancellationToken)
    {
        Record("GetStorage", cancellationToken);
        return Task.FromResult(new StorageUsageDto([.. StorageItems], StorageItems.Sum(item => item.Bytes), TrashBytes, QuotaBytes));
    }

    /// <inheritdoc />
    public Task<ArtifactsClearedDto> ClearArtifactsAsync(Guid projectId, bool rendersOnly, CancellationToken cancellationToken)
    {
        Record($"ClearArtifacts {projectId}|{rendersOnly}", cancellationToken);
        var cleared = StorageItems.Where(item => item.ProjectId == projectId && (!rendersOnly || item.Folder == "renders")).ToList();
        foreach (var item in cleared)
        {
            StorageItems.Remove(item);
            TrashBytes += item.Bytes;
        }

        return Task.FromResult(new ArtifactsClearedDto(cleared.Sum(item => item.Count), cleared.Sum(item => item.Bytes)));
    }
}
