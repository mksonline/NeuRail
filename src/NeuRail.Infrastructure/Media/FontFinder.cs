using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace NeuRail.Infrastructure.Media;

/// <summary>The administrator's settings for the media widgets (<c>Flowchemy:Media</c>, M13.2).</summary>
public sealed class MediaOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Flowchemy:Media";

    /// <summary>Folders searched for fonts; empty means the system's usual font folders.</summary>
    public IList<string> FontFolders { get; } = [];
}

/// <summary>
/// Finds an installed font to letter Doodle Video's text (M13.2, FCH8310; SkiaSharp since M13.4c): the deck theme's font
/// when it is installed, else a common sans. Fonts in the configured folders come first, then the system's font manager,
/// then the usual font folders. No font is bundled (Q12). Typefaces are found once and kept for the process.
/// </summary>
/// <param name="options">The font folders.</param>
/// <param name="logger">Logs folders that can't be read.</param>
public sealed partial class FontFinder(IOptions<MediaOptions> options, ILogger<FontFinder> logger)
{
    /// <summary>The fonts tried, in order, when the theme's font isn't installed.</summary>
    public static IReadOnlyList<string> Fallbacks { get; } =
        ["Arial", "Liberation Sans", "DejaVu Sans", "Noto Sans", "Helvetica", "Segoe UI", "Calibri", "Verdana", "Open Sans", "Roboto", "FreeSans"];

    /// <summary>The largest font file read, in bytes.</summary>
    public const long MaxBytes = 32L * 1024 * 1024;

    private const int MaxFiles = 5000;

    private readonly ConcurrentDictionary<string, SKTypeface?> _fonts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<IReadOnlyList<(string Path, string Family, int Rank)>> _index = new(() => Index(Folders(options.Value), logger));
    private readonly bool _configured = options.Value.FontFolders.Count > 0;

    /// <summary>The font for a theme: its own font when installed, else the first fallback that is.</summary>
    /// <param name="family">The theme's font family, or <see langword="null"/>.</param>
    /// <returns>The typeface, or <see langword="null"/> when no font is installed at all.</returns>
    public SKTypeface? Find(string? family)
    {
        foreach (var name in (string.IsNullOrWhiteSpace(family) ? [] : new[] { family.Trim() }).Concat(Fallbacks))
        {
            if (_fonts.GetOrAdd(name, Load) is { } typeface)
            {
                return typeface;
            }
        }

        // Anything installed beats lettering nothing.
        return _index.Value.Select(entry => _fonts.GetOrAdd(entry.Path, _ => Read(entry.Path))).FirstOrDefault(typeface => typeface is not null);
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

    /// <summary>Lists the TrueType and OpenType fonts in folders by family, upright regular weights first.</summary>
    /// <param name="folders">The folders.</param>
    /// <param name="logger">Logs folders that can't be read.</param>
    /// <returns>Each font's path, family and rank (0 is an upright regular weight).</returns>
    internal static IReadOnlyList<(string Path, string Family, int Rank)> Index(IReadOnlyList<string> folders, ILogger logger)
    {
        var fonts = new List<(string Path, string Family, int Rank)>();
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
                using var typeface = Read(file);
                if (typeface is { FamilyName.Length: > 0 })
                {
                    fonts.Add((file, typeface.FamilyName, Rank(typeface)));
                }
            }
        }

        return [.. fonts.OrderBy(font => font.Rank).ThenBy(font => font.Path, StringComparer.Ordinal)];
    }

    // A family from the configured folders, else (without configured folders) the system's font manager, else the folders.
    private SKTypeface? Load(string family)
    {
        if (!_configured && SKFontManager.Default.MatchFamily(family) is { } system)
        {
            // A font manager may substitute a similar family; only the family asked for counts.
            if (system.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase) && system.GlyphCount > 0)
            {
                return system;
            }

            system.Dispose();
        }

        return _index.Value.Where(font => font.Family.Equals(family, StringComparison.OrdinalIgnoreCase)).Select(font => Read(font.Path)).FirstOrDefault(typeface => typeface is not null);
    }

    private static SKTypeface? Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length is <= 0 or > MaxBytes)
            {
                return null;
            }

            // Read into memory, so the font file isn't kept open (or locked) for the life of the process.
            using var data = SKData.CreateCopy(File.ReadAllBytes(path));
            var typeface = SKTypeface.FromData(data);
            if (typeface is { GlyphCount: > 0 })
            {
                return typeface;
            }

            typeface?.Dispose();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int Rank(SKTypeface typeface) =>
        (typeface.FontSlant == SKFontStyleSlant.Upright ? 0 : 2) + (typeface.FontWeight is >= 350 and <= 450 ? 0 : typeface.FontWeight is > 450 and <= 550 ? 1 : 2);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The font folder {Folder} couldn't be read")]
    private static partial void LogFolderUnreadable(ILogger logger, Exception exception, string folder);
}
