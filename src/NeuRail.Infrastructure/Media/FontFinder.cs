using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Media;

/// <summary>The administrator's settings for the media widgets (<c>Flowchemy:Media</c>, M13.2).</summary>
public sealed class MediaOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Flowchemy:Media";

    /// <summary>Folders searched for TrueType fonts; empty means the system's usual font folders.</summary>
    public IList<string> FontFolders { get; } = [];
}

/// <summary>
/// Finds an installed TrueType font to letter Doodle Video's text (M13.2, FCH8310): the deck theme's font when it is
/// installed as TrueType, else a common sans. No font is bundled (Q12). Fonts are read once and kept for the process.
/// </summary>
/// <param name="options">The font folders.</param>
/// <param name="logger">Logs folders that can't be read.</param>
public sealed partial class FontFinder(IOptions<MediaOptions> options, ILogger<FontFinder> logger)
{
    /// <summary>The fonts tried, in order, when the theme's font isn't installed.</summary>
    public static IReadOnlyList<string> Fallbacks { get; } =
        ["Arial", "Liberation Sans", "DejaVu Sans", "Noto Sans", "Helvetica", "Segoe UI", "Calibri", "Verdana", "Open Sans", "Roboto", "FreeSans"];

    private const int MaxFiles = 5000;

    private readonly ConcurrentDictionary<string, TrueTypeFont?> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<IReadOnlyList<(string Path, string Family, string Subfamily)>> _index = new(() => Index(Folders(options.Value), logger));

    /// <summary>The font for a theme: its own font when installed, else the first fallback that is.</summary>
    /// <param name="family">The theme's font family, or <see langword="null"/>.</param>
    /// <returns>The font, or <see langword="null"/> when no TrueType font is installed at all.</returns>
    public TrueTypeFont? Find(string? family)
    {
        foreach (var name in (string.IsNullOrWhiteSpace(family) ? [] : new[] { family.Trim() }).Concat(Fallbacks))
        {
            if (_fonts.GetOrAdd(name, Load) is { } font)
            {
                return font;
            }
        }

        // Anything installed beats lettering nothing.
        return _index.Value.Select(entry => _fonts.GetOrAdd(entry.Path, _ => Read(entry.Path))).FirstOrDefault(font => font is not null);
    }

    /// <summary>The folders searched: the configured ones, else the operating system's usual font folders.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The folders that exist.</returns>
    internal static IReadOnlyList<string> Folders(MediaOptions options)
    {
        if (options.FontFolders.Count > 0)
        {
            return [.. options.FontFolders.Where(Directory.Exists)];
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"),
            Path.Combine(Path.DirectorySeparatorChar.ToString(), "usr", "share", "fonts"),
            Path.Combine(Path.DirectorySeparatorChar.ToString(), "usr", "local", "share", "fonts"),
            Path.Combine(Path.DirectorySeparatorChar.ToString(), "Library", "Fonts"),
            Path.Combine(Path.DirectorySeparatorChar.ToString(), "System", "Library", "Fonts"),
        };
        if (home.Length > 0)
        {
            folders.Add(Path.Combine(home, ".fonts"));
            folders.Add(Path.Combine(home, ".local", "share", "fonts"));
            folders.Add(Path.Combine(home, "Library", "Fonts"));
        }

        return [.. folders.Where(folder => folder.Length > 0 && Directory.Exists(folder)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Lists the TrueType fonts in folders by family, regular styles first.</summary>
    /// <param name="folders">The folders.</param>
    /// <param name="logger">Logs folders that can't be read.</param>
    /// <returns>Each font's path and names.</returns>
    internal static IReadOnlyList<(string Path, string Family, string Subfamily)> Index(IReadOnlyList<string> folders, ILogger logger)
    {
        var fonts = new List<(string Path, string Family, string Subfamily)>();
        foreach (var folder in folders)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 })
                    .Where(file => file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                    .Take(MaxFiles - fonts.Count)
                    .ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                LogFolderUnreadable(logger, exception, folder);
                continue;
            }

            foreach (var file in files)
            {
                if (ReadBytes(file) is { } bytes && TrueTypeFont.ReadNames(bytes) is { } names && names.Family.Length > 0)
                {
                    fonts.Add((file, names.Family, names.Subfamily));
                }
            }
        }

        return [.. fonts.OrderBy(font => Rank(font.Subfamily)).ThenBy(font => font.Path, StringComparer.Ordinal)];
    }

    private TrueTypeFont? Load(string family) =>
        _index.Value.Where(font => font.Family.Equals(family, StringComparison.OrdinalIgnoreCase)).Select(font => Read(font.Path)).FirstOrDefault(font => font is not null);

    private static TrueTypeFont? Read(string path) => ReadBytes(path) is { } bytes ? TrueTypeFont.TryLoad(bytes) : null;

    private static byte[]? ReadBytes(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Length is > 0 and <= TrueTypeFont.MaxBytes ? File.ReadAllBytes(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int Rank(string subfamily) => subfamily.ToUpperInvariant() switch
    {
        "REGULAR" or "BOOK" or "NORMAL" or "ROMAN" => 0,
        "MEDIUM" => 1,
        _ => 2,
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "The font folder {Folder} couldn't be read")]
    private static partial void LogFolderUnreadable(ILogger logger, Exception exception, string folder);
}
