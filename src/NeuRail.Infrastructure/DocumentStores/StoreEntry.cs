namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>A file or folder in a store (Browse).</summary>
/// <param name="Name">The name.</param>
/// <param name="Path">The path inside the store, <c>/</c> between names.</param>
/// <param name="IsFolder">Whether it is a folder.</param>
/// <param name="Size">A file's size in bytes; <see langword="null"/> for a folder.</param>
/// <param name="ModifiedAt">When it last changed (UTC), when known.</param>
public sealed record StoreEntry(string Name, string Path, bool IsFolder, long? Size, DateTime? ModifiedAt);

/// <summary>What Test found.</summary>
/// <param name="Success">Whether the store works as set up.</param>
/// <param name="Message">What to tell the user.</param>
public sealed record StoreTestResult(bool Success, string Message);
