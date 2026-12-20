using System.Buffers.Binary;
using System.Text;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// A minimal reader of an installed TrueType font (M13.2): the glyph outlines Doodle Video letters text with. It reads
/// <c>head</c>, <c>maxp</c>, <c>hhea</c>, <c>hmtx</c>, <c>cmap</c> (formats 4 and 12), <c>loca</c>, <c>glyf</c> (simple
/// and composite glyphs) and <c>name</c>; kerning and hinting are ignored, and CFF (PostScript-outline) fonts are not
/// read. Every offset is checked against the file, so a broken or hostile font gives no glyph, never an exception.
/// </summary>
public sealed class TrueTypeFont
{
    /// <summary>The largest font file read.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>The most points one glyph may have, composites included.</summary>
    public const int MaxPoints = 20_000;

    private const int MaxDepth = 8;
    private const int CurveSteps = 6;

    private readonly byte[] _data;
    private readonly int _glyf;
    private readonly int _glyfLength;
    private readonly int[] _loca;
    private readonly ushort[] _advances;
    private readonly Func<int, int> _cmap;

    private TrueTypeFont(byte[] data, string family, string subfamily, int unitsPerEm, int ascender, int descender, int glyf, int glyfLength, int[] loca, ushort[] advances, Func<int, int> cmap)
    {
        _data = data;
        Family = family;
        Subfamily = subfamily;
        UnitsPerEm = unitsPerEm;
        Ascender = ascender;
        Descender = descender;
        _glyf = glyf;
        _glyfLength = glyfLength;
        _loca = loca;
        _advances = advances;
        _cmap = cmap;
    }

    /// <summary>The family name, such as Arial.</summary>
    public string Family { get; }

    /// <summary>The style, such as Regular or Bold.</summary>
    public string Subfamily { get; }

    /// <summary>Font units per em.</summary>
    public int UnitsPerEm { get; }

    /// <summary>The ascender, in font units.</summary>
    public int Ascender { get; }

    /// <summary>The descender, in font units (negative below the baseline).</summary>
    public int Descender { get; }

    /// <summary>Reads a font, or gives <see langword="null"/> when it isn't a TrueType font this reader can use.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <returns>The font, or <see langword="null"/>.</returns>
    public static TrueTypeFont? TryLoad(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxBytes)
        {
            return null;
        }

        try
        {
            var tables = Tables(data);
            if (tables is null
                || !tables.TryGetValue("head", out var head) || !tables.TryGetValue("maxp", out var maxp) || !tables.TryGetValue("hhea", out var hhea)
                || !tables.TryGetValue("hmtx", out var hmtx) || !tables.TryGetValue("cmap", out var cmapTable) || !tables.TryGetValue("loca", out var loca)
                || !tables.TryGetValue("glyf", out var glyf))
            {
                return null;
            }

            var span = data.AsSpan();
            var unitsPerEm = U16(span, head.Offset + 18);
            var longLoca = I16(span, head.Offset + 50) == 1;
            var glyphs = U16(span, maxp.Offset + 4);
            var ascender = I16(span, hhea.Offset + 4);
            var descender = I16(span, hhea.Offset + 6);
            var metrics = U16(span, hhea.Offset + 34);
            if (unitsPerEm is < 16 or > 16384 || glyphs == 0 || metrics == 0 || metrics > glyphs)
            {
                return null;
            }

            var offsets = new int[glyphs + 1];
            for (var index = 0; index <= glyphs; index++)
            {
                offsets[index] = longLoca ? checked((int)U32(span, loca.Offset + (index * 4))) : U16(span, loca.Offset + (index * 2)) * 2;
            }

            var advances = new ushort[glyphs];
            for (var index = 0; index < glyphs; index++)
            {
                advances[index] = U16(span, hmtx.Offset + (Math.Min(index, metrics - 1) * 4));
            }

            var cmap = CharacterMap(data, cmapTable.Offset);
            if (cmap is null)
            {
                return null;
            }

            var (family, subfamily) = tables.TryGetValue("name", out var name) ? Names(data, name.Offset) : (string.Empty, string.Empty);
            return new TrueTypeFont(data, family, subfamily, unitsPerEm, ascender, descender, glyf.Offset, glyf.Length, offsets, advances, cmap);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The family and style a font file names, without reading its glyphs.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <returns>The names, or <see langword="null"/> when the file isn't a TrueType font with glyph outlines.</returns>
    public static (string Family, string Subfamily)? ReadNames(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var tables = Tables(data);
            return tables is not null && tables.ContainsKey("glyf") && tables.TryGetValue("name", out var name) ? Names(data, name.Offset) : null;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The glyph of a character, 0 (the missing glyph) when the font lacks it.</summary>
    /// <param name="codePoint">The Unicode code point.</param>
    /// <returns>The glyph index.</returns>
    public int Glyph(int codePoint)
    {
        try
        {
            var glyph = _cmap(codePoint);
            return glyph >= 0 && glyph < _advances.Length ? glyph : 0;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return 0;
        }
    }

    /// <summary>A glyph's advance width, in font units.</summary>
    /// <param name="glyph">The glyph index.</param>
    /// <returns>The advance.</returns>
    public int Advance(int glyph) => glyph >= 0 && glyph < _advances.Length ? _advances[glyph] : 0;

    /// <summary>A glyph's outline as closed contours of points in font units (y up), curves flattened.</summary>
    /// <param name="glyph">The glyph index.</param>
    /// <returns>The contours; none for a space, a missing glyph or a broken one.</returns>
    public IReadOnlyList<IReadOnlyList<(double X, double Y)>> Outline(int glyph)
    {
        var contours = new List<IReadOnlyList<(double X, double Y)>>();
        try
        {
            var points = 0;
            AddGlyph(glyph, 1, 0, 0, 1, 0, 0, 0, contours, ref points);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException or OverflowException)
        {
            return [];
        }

        return contours;
    }

    /// <summary>The width of a text in font units, from its glyphs' advances.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The width.</returns>
    public int Measure(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += Advance(Glyph(rune.Value));
        }

        return width;
    }

    private void AddGlyph(int glyph, double a, double b, double c, double d, double dx, double dy, int depth, List<IReadOnlyList<(double X, double Y)>> contours, ref int points)
    {
        if (depth > MaxDepth || glyph < 0 || glyph + 1 >= _loca.Length)
        {
            throw new InvalidDataException("Glyph nesting too deep or index out of range.");
        }

        // Every visit counts, empty and composite glyphs included, so components repeated at each level can't multiply the work.
        if (++points > MaxPoints)
        {
            throw new InvalidDataException("Too many glyph visits.");
        }

        var start = _loca[glyph];
        var end = _loca[glyph + 1];
        if (end <= start)
        {
            return;
        }

        if (end > _glyfLength)
        {
            throw new InvalidDataException("Glyph outside the glyf table.");
        }

        var span = _data.AsSpan(_glyf, _glyfLength);
        var contourCount = I16(span, start);
        if (contourCount < 0)
        {
            AddComposite(span, start + 10, a, b, c, d, dx, dy, depth, contours, ref points);
            return;
        }

        var ends = new int[contourCount];
        for (var index = 0; index < contourCount; index++)
        {
            ends[index] = U16(span, start + 10 + (index * 2));
        }

        var count = contourCount == 0 ? 0 : ends[^1] + 1;
        points += count;
        if (points > MaxPoints)
        {
            throw new InvalidDataException("Too many points.");
        }

        var offset = start + 10 + (contourCount * 2);
        offset += 2 + U16(span, offset);
        var flags = new byte[count];
        for (var index = 0; index < count;)
        {
            var flag = span[offset++];
            flags[index++] = flag;
            if ((flag & 8) != 0)
            {
                for (var repeat = span[offset++]; repeat > 0 && index < count; repeat--)
                {
                    flags[index++] = flag;
                }
            }
        }

        var xs = Coordinates(span, ref offset, flags, 2, 16);
        var ys = Coordinates(span, ref offset, flags, 4, 32);
        var first = 0;
        foreach (var last in ends)
        {
            if (last < first || last >= count)
            {
                throw new InvalidDataException("Bad contour end.");
            }

            var contour = new List<(double X, double Y)>();
            Flatten(first, last, flags, xs, ys, contour);
            if (contour.Count > 2)
            {
                contours.Add(contour.Select(point => ((a * point.X) + (c * point.Y) + dx, (b * point.X) + (d * point.Y) + dy)).ToList());
            }

            first = last + 1;
        }
    }

    private void AddComposite(ReadOnlySpan<byte> span, int offset, double a0, double b0, double c0, double d0, double dx0, double dy0, int depth, List<IReadOnlyList<(double X, double Y)>> contours, ref int points)
    {
        int flags;
        do
        {
            flags = U16(span, offset);
            var component = U16(span, offset + 2);
            offset += 4;
            double e, f;
            if ((flags & 1) != 0)
            {
                e = I16(span, offset);
                f = I16(span, offset + 2);
                offset += 4;
            }
            else
            {
                e = (sbyte)span[offset];
                f = (sbyte)span[offset + 1];
                offset += 2;
            }

            if ((flags & 2) == 0)
            {
                e = f = 0; // point matching is not supported: the component stays where it is drawn
            }

            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & 8) != 0)
            {
                a = d = F2Dot14(span, offset);
                offset += 2;
            }
            else if ((flags & 0x40) != 0)
            {
                a = F2Dot14(span, offset);
                d = F2Dot14(span, offset + 2);
                offset += 4;
            }
            else if ((flags & 0x80) != 0)
            {
                a = F2Dot14(span, offset);
                b = F2Dot14(span, offset + 2);
                c = F2Dot14(span, offset + 4);
                d = F2Dot14(span, offset + 6);
                offset += 8;
            }

            // The component's transform, then the parent's.
            AddGlyph(
                component,
                (a0 * a) + (c0 * b), (b0 * a) + (d0 * b), (a0 * c) + (c0 * d), (b0 * c) + (d0 * d),
                (a0 * e) + (c0 * f) + dx0, (b0 * e) + (d0 * f) + dy0,
                depth + 1, contours, ref points);
        }
        while ((flags & 0x20) != 0);
    }

    private static int[] Coordinates(ReadOnlySpan<byte> span, ref int offset, byte[] flags, int shortFlag, int sameFlag)
    {
        var values = new int[flags.Length];
        var value = 0;
        for (var index = 0; index < flags.Length; index++)
        {
            var flag = flags[index];
            if ((flag & shortFlag) != 0)
            {
                var delta = span[offset++];
                value += (flag & sameFlag) != 0 ? delta : -delta;
            }
            else if ((flag & sameFlag) == 0)
            {
                value += I16(span, offset);
                offset += 2;
            }

            values[index] = value;
        }

        return values;
    }

    // Quadratic contour to a polyline: consecutive off-curve points imply an on-curve point midway.
    private static void Flatten(int first, int last, byte[] flags, int[] xs, int[] ys, List<(double X, double Y)> output)
    {
        var count = last - first + 1;
        var points = new List<((double X, double Y) Point, bool On)>(count + 1);
        var start = Enumerable.Range(first, count).FirstOrDefault(index => (flags[index] & 1) != 0, -1);
        if (start < 0)
        {
            // All off-curve: begin at the implied point between the last and the first.
            points.Add((Mid((xs[last], ys[last]), (xs[first], ys[first])), true));
            start = first;
        }

        for (var step = 0; step < count; step++)
        {
            var index = first + ((start - first + step) % count);
            points.Add(((xs[index], ys[index]), (flags[index] & 1) != 0));
        }

        var current = points[0].Point;
        output.Add(current);
        (double X, double Y)? control = null;
        for (var step = 1; step <= points.Count; step++)
        {
            var (point, on) = step == points.Count ? (points[0].Point, true) : points[step];
            if (on)
            {
                if (control is { } quad)
                {
                    Curve(current, quad, point, output);
                }
                else
                {
                    output.Add(point);
                }

                current = point;
                control = null;
            }
            else if (control is { } previous)
            {
                var middle = Mid(previous, point);
                Curve(current, previous, middle, output);
                current = middle;
                control = point;
            }
            else
            {
                control = point;
            }
        }
    }

    private static void Curve((double X, double Y) from, (double X, double Y) control, (double X, double Y) to, List<(double X, double Y)> output)
    {
        for (var step = 1; step <= CurveSteps; step++)
        {
            var t = step / (double)CurveSteps;
            var u = 1 - t;
            output.Add(((u * u * from.X) + (2 * u * t * control.X) + (t * t * to.X), (u * u * from.Y) + (2 * u * t * control.Y) + (t * t * to.Y)));
        }
    }

    private static (double X, double Y) Mid((double X, double Y) a, (double X, double Y) b) => ((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static Dictionary<string, (int Offset, int Length)>? Tables(byte[] data)
    {
        var span = data.AsSpan();
        var version = U32(span, 0);
        if (version is not (0x00010000 or 0x74727565)) // 1.0 or 'true'; 'OTTO' (CFF) and collections are not read
        {
            return null;
        }

        var count = U16(span, 4);
        var tables = new Dictionary<string, (int Offset, int Length)>(StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            var record = 12 + (index * 16);
            var tag = Encoding.ASCII.GetString(span.Slice(record, 4));
            var offset = checked((int)U32(span, record + 8));
            var length = checked((int)U32(span, record + 12));
            if (offset < 0 || length < 0 || offset > data.Length - length)
            {
                return null;
            }

            tables[tag] = (offset, length);
        }

        return tables;
    }

    private static Func<int, int>? CharacterMap(byte[] data, int cmap)
    {
        var span = data.AsSpan();
        var count = U16(span, cmap + 2);
        int? format4 = null, format12 = null;
        for (var index = 0; index < count; index++)
        {
            var record = cmap + 4 + (index * 8);
            var platform = U16(span, record);
            var encoding = U16(span, record + 2);
            var offset = cmap + checked((int)U32(span, record + 4));
            var format = U16(span, offset);
            var unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);
            if (!unicode)
            {
                continue;
            }

            if (format == 12)
            {
                format12 ??= offset;
            }
            else if (format == 4)
            {
                format4 ??= offset;
            }
        }

        if (format12 is { } table12)
        {
            var groups = checked((int)U32(span, table12 + 12));
            if (groups < 0 || groups > (data.Length - table12 - 16) / 12)
            {
                return null;
            }

            return codePoint =>
            {
                var groupSpan = data.AsSpan();
                int low = 0, high = groups - 1;
                while (low <= high)
                {
                    var middle = (low + high) / 2;
                    var group = table12 + 16 + (middle * 12);
                    var first = U32(groupSpan, group);
                    var last = U32(groupSpan, group + 4);
                    if (codePoint < first)
                    {
                        high = middle - 1;
                    }
                    else if (codePoint > last)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        return (int)(U32(groupSpan, group + 8) + (uint)codePoint - first);
                    }
                }

                return 0;
            };
        }

        if (format4 is not { } table4)
        {
            return null;
        }

        var segments = U16(span, table4 + 6) / 2;
        return codePoint =>
        {
            if (codePoint > 0xFFFF)
            {
                return 0;
            }

            var mapSpan = data.AsSpan();
            var ends = table4 + 14;
            var starts = ends + (segments * 2) + 2;
            var deltas = starts + (segments * 2);
            var ranges = deltas + (segments * 2);
            for (var segment = 0; segment < segments; segment++)
            {
                if (codePoint > U16(mapSpan, ends + (segment * 2)))
                {
                    continue;
                }

                var first = U16(mapSpan, starts + (segment * 2));
                if (codePoint < first)
                {
                    return 0;
                }

                var delta = I16(mapSpan, deltas + (segment * 2));
                var rangeOffset = U16(mapSpan, ranges + (segment * 2));
                if (rangeOffset == 0)
                {
                    return (codePoint + delta) & 0xFFFF;
                }

                var glyph = U16(mapSpan, ranges + (segment * 2) + rangeOffset + ((codePoint - first) * 2));
                return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
            }

            return 0;
        };
    }

    private static (string Family, string Subfamily) Names(byte[] data, int name)
    {
        var span = data.AsSpan();
        var count = U16(span, name + 2);
        var strings = name + U16(span, name + 4);
        string family = string.Empty, subfamily = string.Empty, typographic = string.Empty, typographicSub = string.Empty;
        for (var index = 0; index < count; index++)
        {
            var record = name + 6 + (index * 12);
            var platform = U16(span, record);
            var language = U16(span, record + 4);
            var id = U16(span, record + 6);
            var length = U16(span, record + 8);
            var offset = strings + U16(span, record + 10);
            if (id is not (1 or 2 or 16 or 17) || offset + length > data.Length)
            {
                continue;
            }

            string text;
            if (platform == 3 && language == 0x409 || platform == 0)
            {
                text = Encoding.BigEndianUnicode.GetString(span.Slice(offset, length));
            }
            else if (platform == 1 && language == 0)
            {
                text = Encoding.Latin1.GetString(span.Slice(offset, length));
            }
            else
            {
                continue;
            }

            switch (id)
            {
                case 1 when family.Length == 0: family = text; break;
                case 2 when subfamily.Length == 0: subfamily = text; break;
                case 16 when typographic.Length == 0: typographic = text; break;
                case 17 when typographicSub.Length == 0: typographicSub = text; break;
            }
        }

        return (typographic.Length > 0 ? typographic : family, typographicSub.Length > 0 ? typographicSub : subfamily);
    }

    private static ushort U16(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));

    private static short I16(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadInt16BigEndian(span.Slice(offset, 2));

    private static uint U32(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadUInt32BigEndian(span.Slice(offset, 4));

    private static double F2Dot14(ReadOnlySpan<byte> span, int offset) => I16(span, offset) / 16384.0;
}
