namespace NeuRail.Web.Client.Api;

/// <summary>A folder of a store, as Browse lists it.</summary>
/// <param name="Path">The folder inside the store; empty for the store's own folder.</param>
/// <param name="Entries">Its subfolders (when the store includes them), then its files of the store's types.</param>
public sealed record StoreBrowseDto(string Path, IReadOnlyList<StoreEntryDto> Entries);

/// <summary>A file or folder in a store.</summary>
/// <param name="Name">The name.</param>
/// <param name="Path">The path inside the store.</param>
/// <param name="IsFolder">Whether it is a folder.</param>
/// <param name="Size">A file's size in bytes.</param>
/// <param name="ModifiedAt">When it last changed (UTC), when known.</param>
public sealed record StoreEntryDto(string Name, string Path, bool IsFolder, long? Size, DateTime? ModifiedAt);

/// <summary>What a store's Test found.</summary>
/// <param name="Success">Whether the store works as set up.</param>
/// <param name="Message">What to tell the user.</param>
public sealed record StoreTestDto(bool Success, string Message);
