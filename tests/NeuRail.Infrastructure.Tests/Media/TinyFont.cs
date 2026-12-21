using System.Buffers.Binary;
using System.Text;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// Builds a tiny TrueType font in memory for tests (1000 units per em): glyph 0 empty, glyph 1 a square ("A", advance
/// 600), glyph 2 a curved shape made only of off-curve points ("O"), glyph 3 a composite of the square moved right by
/// 300 units ("B"), and the space (advance 250, no outline). It has the tables a system font engine (DirectWrite,
/// FreeType, Core Text) needs to read TrueType outlines: a version 1.0 <c>maxp</c>, <c>head</c>'s magic number,
/// <c>OS/2</c> and <c>post</c>.
/// </summary>
internal static class TinyFont
{
    public static byte[] Build(string family = "Tiny Sans", string subfamily = "Regular", bool format12 = false, bool longLoca = false, bool bomb = false)
    {
        var glyphs = new List<byte[]> { Array.Empty<byte>(), Square(), Round(), bomb ? Bomb() : Composite() };
        var glyf = new List<byte>();
        var offsets = new List<int>();
        foreach (var glyph in glyphs)
        {
            offsets.Add(glyf.Count);
            glyf.AddRange(glyph);
            while (glyf.Count % 4 != 0)
            {
                glyf.Add(0);
            }
        }

        offsets.Add(glyf.Count);
        offsets.Add(glyf.Count); // glyph 4, the space: empty
        var count = 5;

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = Head(longLoca),
            ["maxp"] = Maxp(count),
            ["hhea"] = Hhea(count),
            ["hmtx"] = Hmtx([500, 600, 700, 900, 250]),
            ["cmap"] = format12 ? Cmap12() : Cmap4(),
            ["loca"] = Loca(offsets, longLoca),
            ["glyf"] = [.. glyf],
            ["name"] = Name(family, subfamily),
            ["OS/2"] = Os2(subfamily),
            ["post"] = Post(),
        };

        var header = new byte[12 + (16 * tables.Count)];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)tables.Count);
        var body = new List<byte>();
        var index = 0;
        foreach (var (tag, data) in tables)
        {
            var record = 12 + (index++ * 16);
            Encoding.ASCII.GetBytes(tag).CopyTo(header, record);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(record + 8), (uint)(header.Length + body.Count));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(record + 12), (uint)data.Length);
            body.AddRange(data);
            while (body.Count % 4 != 0)
            {
                body.Add(0);
            }
        }

        return [.. header, .. body];
    }

    private static byte[] Square()
    {
        // One contour, 4 on-curve points, x and y as words (flags 1 = on curve).
        var data = new List<byte>();
        Add16(data, 1);
        Add16(data, 0); Add16(data, 0); Add16(data, 500); Add16(data, 700);
        Add16(data, 3); // end point
        Add16(data, 0); // instructions
        data.AddRange([1, 1, 1, 1]);
        foreach (var dx in new[] { 0, 500, 0, -500 })
        {
            Add16(data, dx);
        }

        foreach (var dy in new[] { 0, 0, 700, 0 })
        {
            Add16(data, dy);
        }

        return [.. data];
    }

    private static byte[] Round()
    {
        // Four off-curve points, the last repeated with flag 8 (repeat) and short x/y forms to test them.
        var data = new List<byte>();
        Add16(data, 1);
        Add16(data, 0); Add16(data, 0); Add16(data, 600); Add16(data, 600);
        Add16(data, 3);
        Add16(data, 0);
        // flags: off-curve; x short positive (2|16), y same (32) for point 0; then word coordinates.
        data.AddRange([2 | 16 | 32, 0, 0, 0]);
        data.Add(100); // x0 = +100 (short), y0 same = 0
        foreach (var dx in new[] { 400, 0, -400 })
        {
            Add16(data, dx);
        }

        foreach (var dy in new[] { 0, 600, 0 })
        {
            Add16(data, dy);
        }

        return [.. data];
    }

    private static byte[] Composite()
    {
        var data = new List<byte>();
        Add16(data, -1);
        Add16(data, 0); Add16(data, 0); Add16(data, 800); Add16(data, 700);
        Add16(data, 1 | 2 | 8); // words, x/y values, a scale; no more components
        Add16(data, 1); // glyph 1
        Add16(data, 300);
        Add16(data, 0);
        Add16(data, 0x4000); // scale 1.0 in F2Dot14
        return [.. data];
    }

    // Glyph 3 made of 64 copies of itself: 64^8 visits within the depth limit unless every visit counts.
    private static byte[] Bomb()
    {
        var data = new List<byte>();
        Add16(data, -1);
        Add16(data, 0); Add16(data, 0); Add16(data, 800); Add16(data, 700);
        for (var index = 0; index < 64; index++)
        {
            Add16(data, 1 | 2 | (index < 63 ? 0x20 : 0)); // words, x/y values, more components but the last
            Add16(data, 3);
            Add16(data, 0);
            Add16(data, 0);
        }

        return [.. data];
    }

    private static byte[] Head(bool longLoca)
    {
        var data = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), 0x00010000); // font revision
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), 0x5F0F3CF5); // magic number
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 0x000B); // flags: baseline and left sidebearing at 0, integer scaling
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 1000);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(36), -200); // yMin
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(40), 900); // xMax
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(42), 800); // yMax
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 8); // lowest readable size
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(48), 2); // font direction hint
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(50), (short)(longLoca ? 1 : 0));
        return data;
    }

    private static byte[] Maxp(int glyphs)
    {
        // Version 1.0, as TrueType outlines need (0.5 means CFF outlines).
        var data = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), (ushort)glyphs);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 8); // max points
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 1); // max contours
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), 64 * 8); // max composite points
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 64); // max composite contours
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2); // max zones
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 64); // max component elements
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 1); // max component depth
        return data;
    }

    private static byte[] Hhea(int metrics)
    {
        var data = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(4), 800);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(6), -200);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), (ushort)metrics);
        return data;
    }

    private static byte[] Hmtx(int[] advances)
    {
        var data = new byte[advances.Length * 4];
        for (var index = 0; index < advances.Length; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(index * 4), (ushort)advances[index]);
        }

        return data;
    }

    private static byte[] Loca(List<int> offsets, bool longLoca)
    {
        var data = new List<byte>();
        foreach (var offset in offsets)
        {
            if (longLoca)
            {
                Add32(data, offset);
            }
            else
            {
                Add16(data, offset / 2);
            }
        }

        return [.. data];
    }

    // Format 4: ' ' → 4, 'A' → 1, 'B' → 3 through deltas; 'O' → 2 through the glyph id array; then the 0xFFFF end.
    private static byte[] Cmap4()
    {
        var segments = new (int Start, int End, int Delta, bool Array)[] { (32, 32, 4 - 32, false), (65, 66, 0, true), (79, 79, 2 - 79, false), (0xFFFF, 0xFFFF, 1, false) };
        var sub = new List<byte>();
        Add16(sub, 4);
        Add16(sub, 0); // length, filled below
        Add16(sub, 0);
        Add16(sub, segments.Length * 2);
        Add16(sub, 0); Add16(sub, 0); Add16(sub, 0);
        foreach (var segment in segments)
        {
            Add16(sub, segment.End);
        }

        Add16(sub, 0);
        foreach (var segment in segments)
        {
            Add16(sub, segment.Start);
        }

        foreach (var segment in segments)
        {
            Add16(sub, segment.Delta);
        }

        for (var index = 0; index < segments.Length; index++)
        {
            // The glyph array sits right after the range offsets: from segment 1's slot it is (4 - 1) * 2 bytes away.
            Add16(sub, segments[index].Array ? (segments.Length - index) * 2 : 0);
        }

        Add16(sub, 1); // 'A'
        Add16(sub, 3); // 'B'
        var bytes = sub.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), (ushort)bytes.Length);
        return Cmap(3, 1, bytes);
    }

    private static byte[] Cmap12()
    {
        var groups = new (int Start, int End, int Glyph)[] { (32, 32, 4), (65, 65, 1), (66, 66, 3), (79, 79, 2) };
        var sub = new List<byte>();
        Add16(sub, 12);
        Add16(sub, 0);
        Add32(sub, 16 + (groups.Length * 12));
        Add32(sub, 0);
        Add32(sub, groups.Length);
        foreach (var (start, end, glyph) in groups)
        {
            Add32(sub, start);
            Add32(sub, end);
            Add32(sub, glyph);
        }

        return Cmap(3, 10, [.. sub]);
    }

    private static byte[] Cmap(int platform, int encoding, byte[] sub)
    {
        var data = new List<byte>();
        Add16(data, 0);
        Add16(data, 1);
        Add16(data, platform);
        Add16(data, encoding);
        Add32(data, 12);
        data.AddRange(sub);
        return [.. data];
    }

    private static byte[] Name(string family, string subfamily)
    {
        var strings = new List<byte>();
        var records = new List<(int Id, int Offset, int Length)>();
        foreach (var (id, text) in new[] { (1, family), (2, subfamily) })
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes(text);
            records.Add((id, strings.Count, bytes.Length));
            strings.AddRange(bytes);
        }

        var data = new List<byte>();
        Add16(data, 0);
        Add16(data, records.Count);
        Add16(data, 6 + (records.Count * 12));
        foreach (var (id, offset, length) in records)
        {
            Add16(data, 3); Add16(data, 1); Add16(data, 0x409); Add16(data, id); Add16(data, length); Add16(data, offset);
        }

        data.AddRange(strings);
        return [.. data];
    }

    // Version 4: weight 400 (700 for Bold), metrics matching hhea, the Latin range.
    private static byte[] Os2(string subfamily)
    {
        var data = new byte[96];
        BinaryPrimitives.WriteUInt16BigEndian(data, 4);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(2), 600); // average width
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), (ushort)(subfamily.Equals("Bold", StringComparison.OrdinalIgnoreCase) ? 700 : 400));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 5); // normal width
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(42), 1); // Basic Latin
        "NRTK"u8.CopyTo(data.AsSpan(58)); // vendor
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), (ushort)(subfamily.Equals("Bold", StringComparison.OrdinalIgnoreCase) ? 0x20 : 0x40)); // bold or regular
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 32); // first character
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(66), 79); // last character
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(68), 800); // typographic ascender
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(70), -200); // typographic descender
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(74), 800); // Windows ascent
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(76), 200); // Windows descent
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(78), 1); // code page Latin 1
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(86), 500); // x height
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(88), 700); // cap height
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(92), 32); // break character
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(94), 1); // longest context
        return data;
    }

    // Version 3: no glyph names.
    private static byte[] Post()
    {
        var data = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00030000);
        return data;
    }

    private static void Add16(List<byte> data, int value)
    {
        data.Add((byte)((value >> 8) & 0xFF));
        data.Add((byte)(value & 0xFF));
    }

    private static void Add32(List<byte> data, int value)
    {
        Add16(data, (value >> 16) & 0xFFFF);
        Add16(data, value & 0xFFFF);
    }
}
