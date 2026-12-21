using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Media.Shared;

/// <summary>A music file read from a store: its bytes and its extension.</summary>
/// <param name="Content">The file's bytes.</param>
/// <param name="Extension">Its extension, lower case, such as <c>.mp3</c>.</param>
internal sealed record MusicFile(byte[] Content, string Extension);

/// <summary>
/// Store files the media widgets read (rule of two: Doodle Video and Audio Narration): capped reads, background music
/// that fails soft (FCH8309) and storyboard text from a .docx, .txt or .md file.
/// </summary>
internal static class MediaFiles
{
    /// <summary>
    /// The label of what the widget will read before it reads it (DEC-099): the step's label so far, raised by the store's
    /// label when the widget reads from that store. Asked up front because the voice and assistant decisions come first.
    /// </summary>
    /// <param name="context">The step's context.</param>
    /// <param name="stores">The document stores.</param>
    /// <param name="store">The store the widget reads from, or <see langword="null"/> when it reads none.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The higher label, or <see langword="null"/> when neither is known.</returns>
    public static async Task<Sensitivity?> LabelAsync(IWidgetContext context, IDocumentStores stores, string? store, CancellationToken cancellationToken)
    {
        var step = context.Sensitivity;
        var own = store is null ? null : await stores.SensitivityAsync(store, cancellationToken);
        return Labels.Highest(step, own);
    }

    /// <summary>The largest storyboard or notes file, in bytes.</summary>
    public const int MaxStoryboardBytes = 20 * 1024 * 1024;

    /// <summary>The largest music file read, in bytes (50 MB).</summary>
    public const int MaxMusicBytes = 50 * 1024 * 1024;

    /// <summary>How far the music sits under the voice, in dB.</summary>
    public const double MusicDuckDb = -18;

    /// <summary>Reads a store file within a size limit.</summary>
    /// <param name="stores">The stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="cap">The most bytes read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes, or <see langword="null"/> when the file is larger.</returns>
    public static async Task<byte[]?> ReadCappedAsync(IDocumentStores stores, string store, string path, int cap, CancellationToken cancellationToken)
    {
        await using var content = await stores.OpenReadAsync(store, path, cancellationToken);
        return await BoundedRead.ReadAsync(content, cap, cancellationToken);
    }

    /// <summary>The music file, or null with FCH8309 when it is missing, unreadable or too large.</summary>
    /// <param name="stores">The stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="music">The Music property; empty for none.</param>
    /// <param name="findings">Receives FCH8309.</param>
    /// <param name="output">What gets no music in messages, such as video.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The music, or null.</returns>
    public static async Task<MusicFile?> ReadMusicAsync(IDocumentStores stores, string store, string? music, DeckFindings findings, string output, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(music))
        {
            return null;
        }

        var path = StoreField.Normalize(music);
        const string recommendation = "Use an MP3, WAV or M4A under 50 MB and 30 minutes.";
        try
        {
            if (await ReadCappedAsync(stores, store, path, MaxMusicBytes, cancellationToken) is not { } bytes)
            {
                findings.Warning(0, IssueCodes.MusicUnreadable, $"The music \"{path}\" is larger than {MaxMusicBytes / (1024 * 1024)} MB, so the {output} has no music.", recommendation);
                return null;
            }

            var dot = path.LastIndexOf('.');
            return new MusicFile(bytes, dot < 0 ? string.Empty : path[dot..].ToLowerInvariant());
        }
        catch (Exception exception) when (exception is FileNotFoundException or WidgetException)
        {
            findings.Warning(0, IssueCodes.MusicUnreadable, $"The music \"{path}\" can't be read from the store, so the {output} has no music.", recommendation);
            return null;
        }
    }

    /// <summary>Reads a storyboard file's text: a .docx through the storyboard reader, a .txt or .md as UTF-8.</summary>
    /// <param name="context">The widget's context.</param>
    /// <param name="stores">The stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path, normalized.</param>
    /// <param name="what">What the file is in messages, such as video storyboard.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text.</returns>
    /// <exception cref="WidgetException">The file is missing or too large.</exception>
    public static async Task<string> ReadStoryboardTextAsync(IWidgetContext context, IDocumentStores stores, string store, string path, string what, CancellationToken cancellationToken)
    {
        byte[]? bytes;
        try
        {
            bytes = await ReadCappedAsync(stores, store, path, MaxStoryboardBytes, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            throw new WidgetException($"The store has no {what} \"{path}\".", $"Fix the {Capital(what)} path, or copy the file into the store.");
        }

        if (bytes is null)
        {
            throw new WidgetException($"\"{path}\" is larger than {MaxStoryboardBytes / (1024 * 1024)} MB.", $"Shorten the {what}.");
        }

        using var copy = new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
        if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
        {
            return (await context.Services.GetRequiredService<IStoryboardFileReader>().ReadAsync(copy, path[(path.LastIndexOf('/') + 1)..], cancellationToken)).Text;
        }

        using var reader = new StreamReader(copy, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
