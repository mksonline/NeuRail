using System.Text;

namespace NeuRail.Core.Artifacts;

/// <summary>
/// The naming rules of the artifact workspace (spec §2–§3, DEC-092). File names are
/// <c>&lt;subject&gt;--&lt;kind&gt;[--&lt;qualifier&gt;]--&lt;hash8&gt;.&lt;ext&gt;</c>: lowercase ASCII, <c>-</c> inside a
/// part, <c>--</c> between parts, <c>.</c> for sub-parts of a subject. Folder slugs are cosmetic and built from labels
/// with <see cref="Slug"/>, so no user text ever becomes a path: only <c>[a-z0-9-]</c> reaches the disk.
/// </summary>
public static class ArtifactNames
{
    /// <summary>The longest subject.</summary>
    public const int MaxSubjectLength = 60;

    /// <summary>The longest kind or qualifier.</summary>
    public const int MaxKindLength = 24;

    /// <summary>The longest project or widget slug in a folder name (spec §2).</summary>
    public const int MaxSlugLength = 24;

    /// <summary>The longest workflow id in a folder name (spec §2).</summary>
    public const int MaxWorkflowLength = 16;

    /// <summary>The longest file name (spec §3).</summary>
    public const int MaxFileNameLength = 120;

    /// <summary>Whether a text is a kind, qualifier or operation: lowercase letters and digits, single dashes between them.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> when it follows the rule and is at most <see cref="MaxKindLength"/> long.</returns>
    public static bool IsKind(string? text) => text is { Length: > 0 and <= MaxKindLength } && IsParts(text, allowDots: false);

    /// <summary>Whether a text is a subject: like a kind, with <c>.</c> between sub-parts, at most <see cref="MaxSubjectLength"/> long.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for a subject.</returns>
    public static bool IsSubject(string? text) => text is { Length: > 0 and <= MaxSubjectLength } && IsParts(text, allowDots: true);

    /// <summary>
    /// A name made safe for a path from any text: lowercase ASCII letters and digits, anything else a single dash, cut at
    /// <paramref name="maxLength"/>. A text with no letter or digit gives <paramref name="fallback"/>.
    /// </summary>
    /// <param name="text">Any text, such as a widget's label or a file's name.</param>
    /// <param name="maxLength">The longest slug.</param>
    /// <param name="fallback">The slug when nothing is left.</param>
    /// <returns>The slug.</returns>
    public static string Slug(string? text, int maxLength = MaxSlugLength, string fallback = "item")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        var slug = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(char.ToLowerInvariant(c));
            }
            else if (char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }

            if (slug.Length >= maxLength)
            {
                break;
            }
        }

        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? fallback : result;
    }

    /// <summary>A subject from any text, such as a document's name: <see cref="Slug"/> at the subject's length.</summary>
    /// <param name="text">The text.</param>
    /// <param name="fallback">The subject when nothing is left.</param>
    /// <returns>A valid subject.</returns>
    public static string Subject(string? text, string fallback = "item") => Slug(text, MaxSubjectLength, fallback);

    /// <summary>The file extension for a media type, without the dot; <c>bin</c> for an unknown one.</summary>
    /// <param name="mediaType">The media type, such as <c>application/json</c>.</param>
    /// <returns>The extension.</returns>
    public static string Extension(string mediaType) => mediaType switch
    {
        "application/json" => "json",
        "image/svg+xml" => "svg",
        "text/plain" => "txt",
        "text/markdown" => "md",
        "text/csv" => "csv",
        "image/png" => "png",
        "image/jpeg" => "jpg",
        "application/pdf" => "pdf",
        "audio/mpeg" => "mp3",
        "audio/wav" => "wav",
        "application/x-subrip" => "srt",
        "video/mp4" => "mp4",
        MediaTypes.Pptx => "pptx",
        MediaTypes.Docx => "docx",
        MediaTypes.Xlsx => "xlsx",
        _ => "bin",
    };

    /// <summary>Whether content of a media type is text, so it is scanned for secrets before it is kept.</summary>
    /// <param name="mediaType">The media type.</param>
    /// <returns><see langword="true"/> for text, JSON and SVG.</returns>
    public static bool IsText(string mediaType) =>
        mediaType.StartsWith("text/", StringComparison.Ordinal) || mediaType is "application/json" or "image/svg+xml";

    /// <summary>The file name of an artifact (spec §3), cut to <see cref="MaxFileNameLength"/> by shortening the subject.</summary>
    /// <param name="subject">The subject.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="qualifier">The qualifier, if any.</param>
    /// <param name="hash">The content hash; its first 8 digits go in the name.</param>
    /// <param name="mediaType">The media type, which gives the extension.</param>
    /// <returns>The file name.</returns>
    public static string FileName(string subject, string kind, string? qualifier, string hash, string mediaType)
    {
        var tail = $"--{kind}{(qualifier is { Length: > 0 } ? "--" + qualifier : string.Empty)}--{ArtifactHash.Short(hash)}.{Extension(mediaType)}";
        var room = Math.Max(1, MaxFileNameLength - tail.Length);
        return (subject.Length > room ? subject[..room].TrimEnd('-', '.') : subject) + tail;
    }

    /// <summary>
    /// The id shown for an artifact (spec §3): <c>&lt;project&gt;[:&lt;workflow&gt;]/&lt;widget&gt;/&lt;kind&gt;/&lt;subject&gt;@&lt;hash8&gt;</c>,
    /// leaving out <c>:main</c>.
    /// </summary>
    /// <param name="projectSlug">The project's slug.</param>
    /// <param name="workflowId">The workflow's id.</param>
    /// <param name="widgetSlug">The widget's slug.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="subject">The subject.</param>
    /// <param name="hash">The content hash.</param>
    /// <returns>The display id.</returns>
    public static string DisplayId(string projectSlug, string workflowId, string widgetSlug, string kind, string subject, string hash) =>
        $"{projectSlug}{(workflowId == "main" ? string.Empty : ":" + workflowId)}/{widgetSlug}/{kind}/{subject}@{ArtifactHash.Short(hash)}";

    /// <summary>The folder name of an artifact folder kind (spec §2).</summary>
    /// <param name="folder">The folder.</param>
    /// <returns><c>sources</c>, <c>inferences</c>, <c>renders</c>, <c>packages</c> or <c>files</c>.</returns>
    public static string FolderName(ArtifactFolder folder) => folder switch
    {
        ArtifactFolder.Sources => "sources",
        ArtifactFolder.Inferences => "inferences",
        ArtifactFolder.Renders => "renders",
        ArtifactFolder.Packages => "packages",
        ArtifactFolder.Files => "files",
        _ => throw new ArgumentOutOfRangeException(nameof(folder), folder, "Not an artifact folder."),
    };

    /// <summary>Checks a draft's names: the folder, subject, kind, qualifier and media type.</summary>
    /// <param name="draft">The draft.</param>
    /// <returns>What is wrong, or <see langword="null"/> when the names are fine.</returns>
    public static string? Problem(ArtifactDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (!Enum.IsDefined(draft.Folder))
        {
            return "The folder isn't one of sources, inferences, renders or packages.";
        }

        if (!IsSubject(draft.Subject))
        {
            return $"A subject is 1 to {MaxSubjectLength} lowercase letters, digits, dashes and dots, such as slide-03.chart-1.";
        }

        if (!IsKind(draft.Kind))
        {
            return $"A kind is 1 to {MaxKindLength} lowercase letters, digits and dashes, such as parsed.";
        }

        if (draft.Qualifier is not null && !IsKind(draft.Qualifier))
        {
            return $"A qualifier is 1 to {MaxKindLength} lowercase letters, digits and dashes, such as en-ca.";
        }

        return IsMediaType(draft.MediaType) ? null : "The media type must look like application/json.";
    }

    private static bool IsMediaType(string? text) =>
        text is { Length: > 2 and <= 100 } && text.Count(c => c == '/') == 1 && text[0] != '/' && text[^1] != '/'
        && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '/' or '.' or '+' or '-');

    private static bool IsParts(string text, bool allowDots)
    {
        var previous = '-';
        foreach (var c in text)
        {
            var separator = c == '-' || (allowDots && c == '.');
            if (!separator && !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c))
            {
                return false;
            }

            if (separator && (previous is '-' or '.'))
            {
                return false;
            }

            previous = c;
        }

        return previous is not ('-' or '.');
    }
}
