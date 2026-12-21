using NeuRail.Core.Artifacts;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Reads a stream or a kept artifact into memory within a size limit, stopping one buffer past it so a huge file is
/// never held whole. Each caller decides what too large means for it: an error, a warning, or doing the work again.
/// </summary>
internal static class BoundedRead
{
    private const int BufferBytes = 81920;

    /// <summary>Reads a stream to its end.</summary>
    /// <param name="content">The stream.</param>
    /// <param name="maxBytes">The most bytes to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes, or <see langword="null"/> when the stream is longer than <paramref name="maxBytes"/>.</returns>
    public static async Task<byte[]?> ReadAsync(Stream content, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var copy = new MemoryStream();
        var buffer = new byte[BufferBytes];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (copy.Length + read > maxBytes)
            {
                return null;
            }

            copy.Write(buffer, 0, read);
        }

        return copy.ToArray();
    }

    /// <summary>Reads a kept artifact.</summary>
    /// <param name="artifacts">The artifact store.</param>
    /// <param name="kept">The artifact.</param>
    /// <param name="maxBytes">The most bytes to accept.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The bytes, or <see langword="null"/> when the artifact is larger than <paramref name="maxBytes"/> or its file went
    /// with a sweep, so the caller makes it again.
    /// </returns>
    public static async Task<byte[]?> ReadKeptAsync(IArtifactStore artifacts, ArtifactRef kept, long maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(kept);
        if (kept.Size > maxBytes)
        {
            return null;
        }

        try
        {
            await using var stream = await artifacts.OpenReadAsync(kept, cancellationToken);
            return await ReadAsync(stream, maxBytes, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
