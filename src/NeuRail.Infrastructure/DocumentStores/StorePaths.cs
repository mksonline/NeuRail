using System.Buffers;
using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Infrastructure.Tables.Engines;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>
/// The rules for paths inside a document store (R1.40): relative, <c>/</c> between folders, and each name safe on every
/// system, so a path can never climb out of its store or name a device, a drive or an alternate data stream.
/// </summary>
public static partial class StorePaths
{
    /// <summary>The longest path.</summary>
    public const int MaxLength = 1024;

    /// <summary>The longest name of a folder or file.</summary>
    public const int MaxNameLength = 255;

    /// <summary>The deepest path, in names.</summary>
    public const int MaxDepth = 32;

    /// <summary>The most file types a store may offer.</summary>
    public const int MaxFileTypes = 20;

    /// <summary>
    /// The file types a store offers when none are given: every type a document parser reads (R1.56). Stores made
    /// before M8 still at <see cref="OldDefaultFileTypes"/> were moved to it by the migration <c>AddRunsAndTemplates</c>.
    /// </summary>
    public static IReadOnlyList<string> DefaultFileTypes { get; } = [".md", ".txt", ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".tsv"];

    /// <summary><see cref="DefaultFileTypes"/> as stored: separated by commas.</summary>
    public const string DefaultFileTypesText = ".md,.txt,.pdf,.docx,.pptx,.xlsx,.csv,.tsv";

    /// <summary>The default before M8, as stored.</summary>
    public const string OldDefaultFileTypes = ".md,.txt";

    // \ and / separate, : names drives and streams, the rest Windows refuses; control characters everywhere.
    private static readonly SearchValues<char> Refused = SearchValues.Create("<>:\"|?*\\/");

    /// <summary>Checks a path and writes it the one way NeuRail stores it: no leading or trailing <c>/</c>.</summary>
    /// <param name="path">The path, such as <c>Contracts/2026</c>; empty or <see langword="null"/> for the store's own folder.</param>
    /// <param name="normalized">The path as stored, or empty.</param>
    /// <param name="problem">Why the path is refused, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the path is allowed.</returns>
    public static bool TryNormalize(string? path, out string normalized, out string? problem)
    {
        normalized = string.Empty;
        problem = null;
        var text = path?.Trim() ?? string.Empty;
        if (text.Length > MaxLength)
        {
            problem = $"Keep the path to {MaxLength} characters.";
            return false;
        }

        if (text.Contains('\\', StringComparison.Ordinal))
        {
            problem = "Use / between folders.";
            return false;
        }

        text = text.Trim('/');
        if (text.Length == 0)
        {
            return true;
        }

        var names = text.Split('/');
        if (names.Length > MaxDepth)
        {
            problem = $"Keep the path to {MaxDepth} folders deep.";
            return false;
        }

        foreach (var name in names)
        {
            if (NameProblem(name) is { } refused)
            {
                problem = refused;
                return false;
            }
        }

        normalized = text;
        return true;
    }

    /// <summary>A normalized path as messages show it: <c>/</c> for the store's own folder.</summary>
    /// <param name="normalized">A path from <see cref="TryNormalize"/>.</param>
    /// <returns>The path, or <c>/</c> when it is empty.</returns>
    public static string Shown(string normalized) => string.IsNullOrEmpty(normalized) ? "/" : normalized;

    /// <summary>The names of a normalized path, in order; none for the store's own folder.</summary>
    /// <param name="normalized">A path from <see cref="TryNormalize"/>.</param>
    /// <returns>The names.</returns>
    public static string[] Names(string normalized) => normalized.Length == 0 ? [] : normalized.Split('/');

    /// <summary>Joins two normalized paths.</summary>
    /// <param name="first">The first path, possibly empty.</param>
    /// <param name="second">The second path, possibly empty.</param>
    /// <returns>The joined path.</returns>
    public static string Combine(string first, string second) =>
        first.Length == 0 ? second : second.Length == 0 ? first : $"{first}/{second}";

    /// <summary>
    /// Whether a file holds rows NeuRail reads and masks, as a table or as a database: handing it out whole would show
    /// what every run hides.
    /// </summary>
    /// <param name="path">A path in a store.</param>
    /// <returns><see langword="true"/> for a CSV or TSV file, an Excel workbook or a SQLite database.</returns>
    public static bool HoldsRows(string path) =>
        TableFiles.CanRead(path) || SqliteEngine.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a name is hidden by convention (it starts with a dot); hidden files and folders are skipped.</summary>
    /// <param name="name">A file or folder name.</param>
    /// <returns><see langword="true"/> for a hidden name.</returns>
    public static bool IsHidden(string name) => name.StartsWith('.');

    /// <summary>Reads a list of file types such as <c>.md, .txt</c>: each a dot and 1 to 16 letters or digits.</summary>
    /// <param name="types">The types; empty or <see langword="null"/> gives <see cref="DefaultFileTypes"/>.</param>
    /// <param name="parsed">The types, lowercase, each once, in order.</param>
    /// <param name="problem">Why the list is refused, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the list is allowed.</returns>
    public static bool TryParseFileTypes(IEnumerable<string>? types, out IReadOnlyList<string> parsed, out string? problem)
    {
        var list = new List<string>();
        foreach (var raw in types ?? [])
        {
            var type = raw?.Trim().ToLowerInvariant() ?? string.Empty;
            if (type.Length > 0 && !type.StartsWith('.'))
            {
                type = "." + type;
            }

            if (!FileType().IsMatch(type))
            {
                parsed = [];
                problem = "Write each file type as a dot and 1 to 16 letters or digits, such as .md.";
                return false;
            }

            if (!list.Contains(type))
            {
                list.Add(type);
            }
        }

        if (list.Count > MaxFileTypes)
        {
            parsed = [];
            problem = $"Offer at most {MaxFileTypes} file types.";
            return false;
        }

        parsed = list.Count == 0 ? DefaultFileTypes : list;
        problem = null;
        return true;
    }

    /// <summary>Whether a file name has one of the types, ignoring case; a bare extension such as <c>.md</c> has none.</summary>
    /// <param name="fileName">The file name.</param>
    /// <param name="types">The types, lowercase with their dot.</param>
    /// <returns><see langword="true"/> when the name ends with one of them.</returns>
    public static bool HasType(string fileName, IEnumerable<string> types)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension.Length > 0 && Path.GetFileNameWithoutExtension(fileName).Length > 0 && types.Contains(extension);
    }

    private static string? NameProblem(string name)
    {
        if (name.Length == 0)
        {
            return "A path can't have an empty folder name (//).";
        }

        if (name is "." or "..")
        {
            return "A path can't use . or .. to move between folders.";
        }

        if (name.Length > MaxNameLength)
        {
            return $"Keep each name to {MaxNameLength} characters.";
        }

        if (name.AsSpan().IndexOfAny(Refused) >= 0 || name.Any(char.IsControl))
        {
            return $"\"{ShownName(name)}\" has a character a path can't use: < > : \" | ? * \\ or a control character.";
        }

        if (name.EndsWith('.') || name.EndsWith(' ') || name.StartsWith(' '))
        {
            return $"\"{ShownName(name)}\" can't start with a space or end with a space or a dot.";
        }

        // Windows ignores trailing spaces and dots of the part before the first dot: "con .txt" is CON too.
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (DeviceName().IsMatch((dot < 0 ? name : name[..dot]).TrimEnd(' ', '.')))
        {
            return $"\"{ShownName(name)}\" is a device name on Windows.";
        }

        return null;
    }

    // Problems repeat what the user typed, so control characters are left out of it.
    private static string ShownName(string name) => new([.. name.Where(c => !char.IsControl(c)).Take(64)]);

    [GeneratedRegex(@"^\.[a-z0-9]{1,16}$", RegexOptions.CultureInvariant)]
    private static partial Regex FileType();

    [GeneratedRegex(@"^(con|prn|aux|nul|conin\$|conout\$|com[0-9¹²³]|lpt[0-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
}
