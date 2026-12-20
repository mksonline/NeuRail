using System.Buffers.Binary;
using System.Text;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>A chapter marker: its title and where it starts and ends.</summary>
/// <param name="Title">The chapter's title.</param>
/// <param name="Start">Its start.</param>
/// <param name="End">Its end.</param>
internal sealed record Id3Chapter(string Title, TimeSpan Start, TimeSpan End);

/// <summary>
/// Writes the narration's ID3v2.3 tag (M13.3 plan §4 "Audio", §5 G5): title (TIT2), author (TPE1), genre Speech (TCON),
/// NeuRail as the encoder (TSSE), and chapters by the ID3v2 Chapter Frame Addendum: one CTOC listing every CHAP, each
/// CHAP with its start and end in milliseconds and its own TIT2. Text is UTF-16 with a byte order mark, which every
/// ID3v2.3 reader accepts.
/// </summary>
internal static class Id3Writer
{
    /// <summary>The most chapters a table of contents lists (its count is one byte).</summary>
    public const int MaxChapters = 255;

    /// <summary>The longest text kept in a frame, in characters.</summary>
    public const int MaxText = 500;

    /// <summary>Writes the tag.</summary>
    /// <param name="title">The title.</param>
    /// <param name="author">The author, or null.</param>
    /// <param name="chapters">The chapters, in order; at most <see cref="MaxChapters"/> are written.</param>
    /// <returns>The tag's bytes, to put before the MP3's frames.</returns>
    public static byte[] Write(string title, string? author, IReadOnlyList<Id3Chapter> chapters)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(chapters);
        using var frames = new MemoryStream();
        Frame(frames, "TIT2", Text(title));
        if (!string.IsNullOrWhiteSpace(author))
        {
            Frame(frames, "TPE1", Text(author));
        }

        Frame(frames, "TCON", Text("Speech"));
        Frame(frames, "TSSE", Text("NeuRail"));
        var kept = chapters.Take(MaxChapters).ToList();
        if (kept.Count > 0)
        {
            using var toc = new MemoryStream();
            toc.Write("toc\0"u8);
            toc.WriteByte(0x03); // top level, ordered
            toc.WriteByte((byte)kept.Count);
            for (var index = 0; index < kept.Count; index++)
            {
                toc.Write(Encoding.ASCII.GetBytes(Id(index)));
                toc.WriteByte(0);
            }

            Frame(frames, "CTOC", toc.ToArray());
            Span<byte> times = stackalloc byte[16];
            for (var index = 0; index < kept.Count; index++)
            {
                var chapter = kept[index];
                using var body = new MemoryStream();
                body.Write(Encoding.ASCII.GetBytes(Id(index)));
                body.WriteByte(0);
                BinaryPrimitives.WriteUInt32BigEndian(times, Milliseconds(chapter.Start));
                BinaryPrimitives.WriteUInt32BigEndian(times[4..], Milliseconds(chapter.End));
                BinaryPrimitives.WriteUInt32BigEndian(times[8..], uint.MaxValue); // no byte offsets
                BinaryPrimitives.WriteUInt32BigEndian(times[12..], uint.MaxValue);
                body.Write(times);
                Frame(body, "TIT2", Text(chapter.Title));
                Frame(frames, "CHAP", body.ToArray());
            }
        }

        var content = frames.ToArray();
        var tag = new byte[10 + content.Length];
        "ID3"u8.CopyTo(tag);
        tag[3] = 3; // version 2.3.0
        tag[4] = 0;
        tag[5] = 0; // no flags
        var size = content.Length;
        tag[6] = (byte)((size >> 21) & 0x7F);
        tag[7] = (byte)((size >> 14) & 0x7F);
        tag[8] = (byte)((size >> 7) & 0x7F);
        tag[9] = (byte)(size & 0x7F);
        content.CopyTo(tag, 10);
        return tag;
    }

    /// <summary>A chapter's element id: <c>ch1</c>, <c>ch2</c>…</summary>
    /// <param name="index">Its index from 0.</param>
    /// <returns>The id.</returns>
    internal static string Id(int index) => "ch" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static uint Milliseconds(TimeSpan time) => (uint)Math.Clamp(Math.Round(time.TotalMilliseconds), 0, uint.MaxValue - 1);

    // A text frame's body: encoding 1 (UTF-16 with a byte order mark), the text, and a two-byte end.
    private static byte[] Text(string text)
    {
        var cut = text.Length > MaxText ? text[..MaxText] : text;
        var bytes = new List<byte> { 1, 0xFF, 0xFE };
        bytes.AddRange(Encoding.Unicode.GetBytes(cut));
        bytes.AddRange([0, 0]);
        return [.. bytes];
    }

    // An ID3v2.3 frame: id, a plain 32-bit size, two flag bytes, the body.
    private static void Frame(Stream output, string id, byte[] body)
    {
        Span<byte> header = stackalloc byte[10];
        Encoding.ASCII.GetBytes(id, header);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)body.Length);
        output.Write(header);
        output.Write(body);
    }
}
