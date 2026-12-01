using System.Buffers.Binary;

namespace Hypapdf.Fonts;

/// <summary>
/// Reads the Unicode <c>cmap</c> subtable of an embedded TrueType/OpenType font and inverts it (glyph id to Unicode),
/// for composite fonts that have no ToUnicode map.
/// </summary>
internal static class TrueTypeCmap
{
    private const int MaxGlyphs = 65536;

    public static Dictionary<int, string>? GlyphToUnicode(ReadOnlySpan<byte> font)
    {
        try
        {
            return Read(font);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static Dictionary<int, string>? Read(ReadOnlySpan<byte> font)
    {
        if (font.Length < 12)
        {
            return null;
        }

        var start = 0;
        if (font.StartsWith("ttcf"u8))
        {
            start = (int)BinaryPrimitives.ReadUInt32BigEndian(font[12..]);
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(font[(start + 4)..]);
        var cmap = -1;
        for (var i = 0; i < numTables; i++)
        {
            var record = font.Slice(start + 12 + (i * 16), 16);
            if (record.StartsWith("cmap"u8))
            {
                cmap = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
                break;
            }
        }

        if (cmap < 0 || cmap + 4 > font.Length)
        {
            return null;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(font[(cmap + 2)..]);
        var best = -1;
        var bestRank = 0;
        for (var i = 0; i < count; i++)
        {
            var rec = font.Slice(cmap + 4 + (i * 8), 8);
            var platform = BinaryPrimitives.ReadUInt16BigEndian(rec);
            var encoding = BinaryPrimitives.ReadUInt16BigEndian(rec[2..]);
            var rank = (platform, encoding) switch
            {
                (3, 10) => 4,
                (0, 4) or (0, 6) => 3,
                (3, 1) => 2,
                (0, _) => 1,
                _ => 0,
            };
            if (rank > bestRank)
            {
                bestRank = rank;
                best = cmap + (int)BinaryPrimitives.ReadUInt32BigEndian(rec[4..]);
            }
        }

        if (best < 0 || best + 2 > font.Length)
        {
            return null;
        }

        var map = new Dictionary<int, string>();
        var format = BinaryPrimitives.ReadUInt16BigEndian(font[best..]);
        if (format == 4)
        {
            ReadFormat4(font[best..], map);
        }
        else if (format == 12)
        {
            ReadFormat12(font[best..], map);
        }

        return map.Count > 0 ? map : null;
    }

    private static void Add(Dictionary<int, string> map, int glyph, int codePoint)
    {
        if (glyph > 0 && glyph < MaxGlyphs && codePoint is > 0 and <= 0x10FFFF and (< 0xD800 or > 0xDFFF) && !map.ContainsKey(glyph))
        {
            map[glyph] = codePoint < 0x10000 ? Ligatures.Expand(CharStrings.Get(codePoint))! : char.ConvertFromUtf32(codePoint);
        }
    }

    private static void ReadFormat4(ReadOnlySpan<byte> t, Dictionary<int, string> map)
    {
        var segCount = BinaryPrimitives.ReadUInt16BigEndian(t[6..]) / 2;
        var ends = 14;
        var starts = ends + (segCount * 2) + 2;
        var deltas = starts + (segCount * 2);
        var offsets = deltas + (segCount * 2);
        for (var s = 0; s < segCount; s++)
        {
            int end = BinaryPrimitives.ReadUInt16BigEndian(t[(ends + (s * 2))..]);
            int begin = BinaryPrimitives.ReadUInt16BigEndian(t[(starts + (s * 2))..]);
            var delta = BinaryPrimitives.ReadInt16BigEndian(t[(deltas + (s * 2))..]);
            int rangeOffset = BinaryPrimitives.ReadUInt16BigEndian(t[(offsets + (s * 2))..]);
            if (begin == 0xFFFF)
            {
                continue;
            }

            for (var c = begin; c <= end; c++)
            {
                int glyph;
                if (rangeOffset == 0)
                {
                    glyph = (c + delta) & 0xFFFF;
                }
                else
                {
                    var at = offsets + (s * 2) + rangeOffset + ((c - begin) * 2);
                    if (at + 2 > t.Length)
                    {
                        break;
                    }

                    glyph = BinaryPrimitives.ReadUInt16BigEndian(t[at..]);
                    if (glyph != 0)
                    {
                        glyph = (glyph + delta) & 0xFFFF;
                    }
                }

                Add(map, glyph, c);
            }
        }
    }

    private static void ReadFormat12(ReadOnlySpan<byte> t, Dictionary<int, string> map)
    {
        var groups = BinaryPrimitives.ReadUInt32BigEndian(t[12..]);
        for (var g = 0; g < groups && 16 + (g * 12) + 12 <= t.Length; g++)
        {
            var rec = t.Slice(16 + (g * 12), 12);
            var begin = BinaryPrimitives.ReadUInt32BigEndian(rec);
            var end = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(rec[4..]), begin + MaxGlyphs);
            var glyph = BinaryPrimitives.ReadUInt32BigEndian(rec[8..]);
            for (var c = begin; c <= end && c <= 0x10FFFF; c++, glyph++)
            {
                Add(map, (int)glyph, (int)c);
            }
        }
    }
}
