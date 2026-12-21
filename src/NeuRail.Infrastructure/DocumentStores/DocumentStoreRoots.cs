using NeuRail.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>A folder that local or network stores may point into (R1.40).</summary>
/// <param name="Name">The name users see.</param>
/// <param name="FullPath">The absolute path, which never leaves the server.</param>
/// <param name="IsNetwork">Whether it is a network share the server has mounted.</param>
public sealed record StoreRoot(string Name, string FullPath, bool IsNetwork);

/// <summary>
/// The roots the administrator allows (owner decision Q20): from <see cref="DocumentStoreOptions.Roots"/>, or
/// <see cref="DefaultName"/> at <c>&lt;data&gt;/documents</c> when none is configured. No root may be, contain or lie
/// inside the data directory, except <c>&lt;data&gt;/documents</c>, so no store can reach the database, the key ring or
/// uploaded files.
/// </summary>
public sealed class DocumentStoreRoots
{
    /// <summary>The name of the root used when the configuration lists none.</summary>
    public const string DefaultName = "Documents";

    /// <summary>The longest root name.</summary>
    public const int MaxNameLength = 64;

    /// <summary>Resolves and checks the configured roots.</summary>
    /// <param name="storage">Where the data directory is.</param>
    /// <param name="options">The document store settings.</param>
    /// <exception cref="InvalidOperationException">A root is misconfigured; the message says which and why.</exception>
    public DocumentStoreRoots(IOptions<StorageOptions> storage, IOptions<DocumentStoreOptions> options)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(options);
        var data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(storage.Value.DataDirectory));
        DocumentsDirectory = Path.Join(data, "documents");
        var configured = options.Value.Roots;
        if (configured.Count == 0)
        {
            All = [new StoreRoot(DefaultName, DocumentsDirectory, IsNetwork: false)];
            return;
        }

        var roots = new List<StoreRoot>();
        foreach (var root in configured)
        {
            var name = root.Name?.Trim() ?? string.Empty;
            if (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl))
            {
                throw Problem($"a root needs a name of 1 to {MaxNameLength} characters (\"{name}\").");
            }

            if (roots.Any(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw Problem($"two roots are named \"{name}\".");
            }

            if (string.IsNullOrWhiteSpace(root.Path))
            {
                throw Problem($"the root \"{name}\" has no path.");
            }

            if (IsDevicePath(root.Path))
            {
                throw Problem($"the root \"{name}\" uses a device path such as \\\\?\\ or \\\\.\\; give an ordinary path.");
            }

            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.Path, data));

            // Compared as written and, where folders exist, by where their links finally lead.
            if (!IsAllowed(path, data, DocumentsDirectory) || !IsAllowed(Final(path), Final(data), Final(DocumentsDirectory)))
            {
                throw Problem($"the root \"{name}\" may not be, contain or lie inside the data directory (only its documents folder is allowed).");
            }

            roots.Add(new StoreRoot(name, path, root.Network));
        }

        All = roots;
    }

    /// <summary>Every root, in configuration order.</summary>
    public IReadOnlyList<StoreRoot> All { get; }

    /// <summary>The data directory's documents folder, the default root.</summary>
    public string DocumentsDirectory { get; }

    /// <summary>Finds a root by name, ignoring case.</summary>
    /// <param name="name">The root's name.</param>
    /// <returns>The root, or <see langword="null"/> when none has that name.</returns>
    public StoreRoot? Find(string? name) => All.FirstOrDefault(root => string.Equals(root.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Creates the documents folder when it is one of the roots, so the default root works at once.</summary>
    public void CreateDefaultFolder()
    {
        if (All.Any(root => string.Equals(root.FullPath, DocumentsDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            Directory.CreateDirectory(DocumentsDirectory);
        }
    }

    // Compared without case on every system: refusing a little more on a case-sensitive one is the safe side.
    private static bool IsAllowed(string path, string data, string documents) =>
        !IsSameOrInside(data, path) && (!IsSameOrInside(path, data) || IsSameOrInside(path, documents));

    private static bool IsSameOrInside(string path, string folder) =>
        string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool IsDevicePath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)
        || path.StartsWith("//?/", StringComparison.Ordinal) || path.StartsWith("//./", StringComparison.Ordinal);

    // Where a path finally leads: the links of every existing folder on the way are resolved, not just the last
    // one's, so a link in a parent can't point a root into the data directory. Parts that don't exist yet are kept.
    private static string Final(string path) => Final(path, depth: 0);

    private static string Final(string path, int depth)
    {
        const int MaxDepth = 32;
        var root = Path.GetPathRoot(path) ?? string.Empty;
        var parts = path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var index = 0; index < parts.Length; index++)
        {
            var next = Path.Join(current, parts[index]);
            if (!Directory.Exists(next))
            {
                return Path.TrimEndingDirectorySeparator(Path.Join(next, string.Join(Path.DirectorySeparatorChar, parts[(index + 1)..])));
            }

            try
            {
                if (new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                {
                    // The target may sit behind links of its own.
                    next = depth < MaxDepth ? Final(Path.TrimEndingDirectorySeparator(target.FullName), depth + 1) : target.FullName;
                }
            }
            catch (IOException)
            {
                // A link that can't be followed is compared as written.
            }

            current = next;
        }

        return Path.TrimEndingDirectorySeparator(current);
    }

    private static InvalidOperationException Problem(string message) => new($"Flowchemy:DocumentStores:Roots: {message}");
}
