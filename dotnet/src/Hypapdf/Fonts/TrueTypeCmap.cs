using System.Buffers.Binary;

namespace Hypapdf.Fonts;

/// <summary>
/// Reads the Unicode <c>cmap</c> subtable (and the <c>post</c> glyph names) of an embedded TrueType/OpenType font and
/// inverts it (glyph id to Unicode),
/// for composite fonts that have no ToUnicode map.
/// </summary>
internal static partial class TrueTypeCmap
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
        var post = -1;
        for (var i = 0; i < numTables; i++)
        {
            var record = font.Slice(start + 12 + (i * 16), 16);
            if (record.StartsWith("cmap"u8))
            {
                cmap = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            }
            else if (record.StartsWith("post"u8))
            {
                post = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            }
        }

        var map = new Dictionary<int, string>();
        if (cmap >= 0 && cmap + 4 <= font.Length)
        {
            ReadCmap(font, cmap, map);
        }

        if (post >= 0 && post + 34 <= font.Length)
        {
            ReadPost(font[post..], map);
        }

        return map.Count > 0 ? map : null;
    }

    private static void ReadCmap(ReadOnlySpan<byte> font, int cmap, Dictionary<int, string> map)
    {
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
            return;
        }

        var format = BinaryPrimitives.ReadUInt16BigEndian(font[best..]);
        if (format == 4)
        {
            ReadFormat4(font[best..], map);
        }
        else if (format == 12)
        {
            ReadFormat12(font[best..], map);
        }
    }

    /// <summary>Glyph names from the <c>post</c> table (formats 1 and 2), for glyphs the cmap does not cover.</summary>
    private static void ReadPost(ReadOnlySpan<byte> post, Dictionary<int, string> map)
    {
        var format = BinaryPrimitives.ReadUInt32BigEndian(post);
        if (format == 0x00010000)
        {
            for (var gid = 1; gid < MacGlyphNames.Length; gid++)
            {
                AddName(map, gid, MacGlyphNames[gid]);
            }

            return;
        }

        if (format != 0x00020000)
        {
            return;
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(post[32..]);
        var indexes = post.Slice(34, count * 2);
        var names = new List<string>();
        for (var at = 34 + (count * 2); at < post.Length;)
        {
            var length = post[at];
            if (at + 1 + length > post.Length)
            {
                break;
            }

            names.Add(System.Text.Encoding.ASCII.GetString(post.Slice(at + 1, length)));
            at += 1 + length;
        }

        for (var gid = 1; gid < count; gid++)
        {
            int index = BinaryPrimitives.ReadUInt16BigEndian(indexes[(gid * 2)..]);
            var name = index < MacGlyphNames.Length ? MacGlyphNames[index] : index - MacGlyphNames.Length < names.Count ? names[index - MacGlyphNames.Length] : null;
            if (name is not null)
            {
                AddName(map, gid, name);
            }
        }
    }

    private static void AddName(Dictionary<int, string> map, int gid, string name)
    {
        if (!map.ContainsKey(gid) && name != ".notdef" && GlyphList.ToUnicode(name) is { } text)
        {
            map[gid] = Ligatures.Expand(text)!;
        }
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
