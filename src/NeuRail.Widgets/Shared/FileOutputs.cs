using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Keeps the files a widget makes in the workspace and links them (DEC-099): a widget outputs <see cref="FileLink"/>s
/// instead of writing to a store, and Save to Store delivers them. Shared by Presentation, Doodle Video, Audio
/// Narration, Document Writer and Spreadsheet Writer.
/// </summary>
internal static class FileOutputs
{
    /// <summary>The qualifier of files made outside a final run.</summary>
    public const string DraftQualifier = "draft";

    /// <summary>A plain file name from the widget's File name or a default: the subject rules (lowercase ASCII, <c>-</c>, <c>.</c>), no folder, no extension of <paramref name="extensions"/>.</summary>
    /// <param name="name">The File name property, or empty.</param>
    /// <param name="fallback">The name when the property is empty, such as the deck title.</param>
    /// <param name="extensions">Extensions to drop when the user typed one, such as <c>.pptx</c>.</param>
    /// <returns>A valid artifact subject, at most 48 characters so a role can be added.</returns>
    public static string Name(string? name, string fallback, params string[] extensions)
    {
        var text = (string.IsNullOrWhiteSpace(name) ? fallback : name).Trim().Replace('\\', '/');
        text = text[(text.LastIndexOf('/') + 1)..];
        foreach (var extension in extensions)
        {
            if (text.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && text.Length > extension.Length)
            {
                text = text[..^extension.Length];
                break;
            }
        }

        var parts = text.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(part => ArtifactNames.Slug(part, 48, string.Empty)).Where(part => part.Length > 0);
        var subject = string.Join('.', parts);
        subject = subject.Length > 48 ? subject[..48].TrimEnd('-', '.') : subject;
        return subject.Length == 0 ? ArtifactNames.Subject(fallback, "file") : subject;
    }

    // File types a widget makes or reads; a File name ending in one the widget doesn't make is surely a mistake.
    private static readonly string[] KnownExtensions = [".pptx", ".potx", ".docx", ".pdf", ".md", ".txt", ".xlsx", ".csv", ".mp4", ".mp3", ".srt", ".json", ".png", ".jpg"];

    /// <summary>An error when a File name ends in a known file type the widget doesn't make, such as <c>deck.docx</c> for a deck.</summary>
    /// <param name="name">The File name property.</param>
    /// <param name="extensions">The extensions the widget makes, with the dot.</param>
    /// <returns>The issue at <c>fileName</c>, or <see langword="null"/>.</returns>
    public static ValidationIssue? Check(string? name, params string[] extensions)
    {
        var extension = System.IO.Path.GetExtension(name?.Trim() ?? string.Empty).ToLowerInvariant();
        return extension.Length > 0 && KnownExtensions.Contains(extension) && !extensions.Contains(extension)
            ? ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{name!.Trim()}\" ends in {extension}, but this widget makes {string.Join(", ", extensions)}.",
                    "Leave the extension out: the widget adds its own.")
                .AtPath("fileName")
            : null;
    }

    /// <summary>Keeps one file as a Files artifact and returns its link.</summary>
    /// <param name="context">The step's context.</param>
    /// <param name="subject">The file's name without its extension, from <see cref="Name"/>, such as <c>steering-q3.handout</c>.</param>
    /// <param name="family">The family it is saved with, such as <c>steering-q3</c>.</param>
    /// <param name="kind">Its role, such as <c>deck</c> or <c>handout</c>.</param>
    /// <param name="mediaType">Its media type, which gives the extension.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="sensitivity">The highest label of what it was made from, when known.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The link.</returns>
    /// <exception cref="WidgetException">The workspace couldn't keep the file (FCH6011).</exception>
    public static async Task<FileLink> KeepAsync(
        IWidgetContext context, string subject, string family, string kind, string mediaType, ReadOnlyMemory<byte> content, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        if (await TryKeepAsync(context, subject, family, kind, mediaType, content, sensitivity, cancellationToken) is { } kept)
        {
            return kept;
        }

        var name = subject + "." + ArtifactNames.Extension(mediaType);
        var message = $"\"{name}\" was made but the workspace couldn't keep it: it may be over the artifact size cap or the run's budget.";
        const string recommendation = "Ask an administrator to raise the limit on a file's size, or make a smaller file.";
        context.ReportIssue(ValidationIssue.Error(IssueCodes.FileNotKept, message, recommendation));
        throw new WidgetException(message, recommendation) { Code = IssueCodes.FileNotKept };
    }

    /// <summary>Keeps one file as a Files artifact, as <see cref="KeepAsync"/> does, for an optional file.</summary>
    /// <param name="context">The step's context.</param>
    /// <param name="subject">The file's name without its extension.</param>
    /// <param name="family">The family it is saved with.</param>
    /// <param name="kind">Its role.</param>
    /// <param name="mediaType">Its media type.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="sensitivity">The highest label of what it was made from, when known.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The link, or <see langword="null"/> when the workspace didn't keep it.</returns>
    public static async Task<FileLink?> TryKeepAsync(
        IWidgetContext context, string subject, string family, string kind, string mediaType, ReadOnlyMemory<byte> content, Sensitivity? sensitivity, CancellationToken cancellationToken)
    {
        var draft = new ArtifactDraft(ArtifactFolder.Files, subject, kind, mediaType, content)
        {
            Qualifier = context.Run.Mode == RunMode.Final ? null : DraftQualifier,
            Sensitivity = Labels.Highest(context.Sensitivity, sensitivity), // the step's label raises it (DEC-099)
        };
        return await context.Artifacts.PutAsync(draft, cancellationToken) is { } kept ? new FileLink(FileLink.NameOf(kept), kept) { Family = family } : null;
    }
}
