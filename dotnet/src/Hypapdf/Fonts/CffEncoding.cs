using System.Buffers.Binary;

namespace Hypapdf.Fonts;

/// <summary>
/// Reads the built-in encoding of a Compact Font Format program (Adobe Technical Note 5176), bare or inside an
/// OpenType wrapper: the glyph name of each code, from the encoding, the charset and the String INDEX.
/// </summary>
internal static partial class CffEncoding
{
    private const int MaxGlyphs = 65536;
    private const int OpCharset = 15;
    private const int OpEncoding = 16;
    private const int OpCharStrings = 17;
    private const int OpRos = (12 << 8) | 30;

    /// <summary>The glyph names of codes 0 to 255, or null if the program is not a usable CFF font.</summary>
    public static string?[]? Read(ReadOnlySpan<byte> program)
    {
        try
        {
            return Parse(Unwrap(program));
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static ReadOnlySpan<byte> Unwrap(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith("OTTO"u8))
        {
            return data;
        }

        var tables = Card16(data, 4);
        for (var i = 0; i < tables; i++)
        {
            var record = 12 + (16 * i);
            if (Slice(data, record, 16).StartsWith("CFF "u8))
            {
                var offset = BinaryPrimitives.ReadUInt32BigEndian(Slice(data, record + 8, 4));
                var length = BinaryPrimitives.ReadUInt32BigEndian(Slice(data, record + 12, 4));
                if (offset > int.MaxValue || length > int.MaxValue)
                {
                    break;
                }

                return Slice(data, (int)offset, (int)length);
            }
        }

        throw new InvalidDataException("no CFF table");
    }

    private static string?[]? Parse(ReadOnlySpan<byte> cff)
    {
        if (cff.Length < 4 || cff[0] != 1)
        {
            return null;
        }

        var pos = (int)cff[2];
        SkipIndex(cff, ref pos);
        var (topStart, topEnd) = FirstEntry(cff, ref pos);
        var strings = pos;
        var stringCount = Card16(cff, strings);
        SkipIndex(cff, ref pos);

        var charset = 0;
        var encoding = 0;
        var charStrings = -1;
        var operands = new List<double>();
        var top = cff[topStart..topEnd];
        var at = 0;
        while (at < top.Length)
        {
            var b = top[at];
            if (b > 21)
            {
                operands.Add(ReadOperand(top, ref at));
                continue;
            }

            var op = b == 12 ? (12 << 8) | Byte(top, at + 1) : b;
            at += b == 12 ? 2 : 1;
            var operand = operands.Count > 0 ? (int)operands[^1] : 0;
            switch (op)
            {
                case OpRos:
                    return null;
                case OpCharset:
                    charset = operand;
                    break;
                case OpEncoding:
                    encoding = operand;
                    break;
                case OpCharStrings:
                    charStrings = operand;
                    break;
            }

            operands.Clear();
        }

        if (encoding == 0)
        {
            return null;
        }

        if (encoding == 1)
        {
            return Encodings.MacExpert;
        }

        if (charStrings < 0)
        {
            return null;
        }

        var glyphs = Math.Min(Card16(cff, charStrings), MaxGlyphs);
        var sids = Charset(cff, charset, glyphs);
        if (sids is null)
        {
            return null;
        }

        var names = new string?[256];
        var found = false;
        var p = encoding;
        var format = Byte(cff, p++);
        if ((format & 0x7F) == 0)
        {
            var codes = Byte(cff, p++);
            for (var gid = 1; gid <= codes; gid++)
            {
                found |= Assign(names, Byte(cff, p++), gid < sids.Length ? sids[gid] : -1, cff, strings, stringCount);
            }
        }
        else if ((format & 0x7F) == 1)
        {
            var ranges = Byte(cff, p++);
            var gid = 1;
            for (var r = 0; r < ranges; r++)
            {
                var first = Byte(cff, p++);
                var left = Byte(cff, p++);
                for (var code = first; code <= first + left; code++, gid++)
                {
                    found |= Assign(names, code, gid < sids.Length ? sids[gid] : -1, cff, strings, stringCount);
                }
            }
        }
        else
        {
            return null;
        }

        if ((format & 0x80) != 0)
        {
            var supplements = Byte(cff, p++);
            for (var i = 0; i < supplements; i++)
            {
                var code = Byte(cff, p);
                found |= Assign(names, code, Card16(cff, p + 1), cff, strings, stringCount);
                p += 3;
            }
        }

        return found ? names : null;
    }

    private static bool Assign(string?[] names, int code, int sid, ReadOnlySpan<byte> cff, int strings, int stringCount)
    {
        if (code > 255 || sid <= 0)
        {
            return false;
        }

        var name = SidName(cff, strings, stringCount, sid);
        names[code] = name;
        return name is not null;
    }

    /// <summary>The string ID of each glyph, or null for the predefined Expert charsets.</summary>
    private static int[]? Charset(ReadOnlySpan<byte> cff, int offset, int glyphs)
    {
        var sids = new int[glyphs];
        if (offset == 0)
        {
            for (var gid = 0; gid < glyphs; gid++)
            {
                sids[gid] = gid;
            }

            return sids;
        }

        if (offset is 1 or 2)
        {
            return null;
        }

        var p = offset;
        var format = Byte(cff, p++);
        var g = 1;
        if (format == 0)
        {
            for (; g < glyphs; g++, p += 2)
            {
                sids[g] = Card16(cff, p);
            }

            return sids;
        }

        if (format is not (1 or 2))
        {
            return null;
        }

        while (g < glyphs)
        {
            var first = Card16(cff, p);
            var left = format == 1 ? Byte(cff, p + 2) : Card16(cff, p + 2);
            p += format == 1 ? 3 : 4;
            for (var i = 0; i <= left && g < glyphs; i++, g++)
            {
                sids[g] = first + i;
            }
        }

        return sids;
    }

    private static string? SidName(ReadOnlySpan<byte> cff, int strings, int stringCount, int sid)
    {
        if (sid < StandardStrings.Length)
        {
            return StandardStrings[sid];
        }

        var index = sid - StandardStrings.Length;
        if (index >= stringCount)
        {
            return null;
        }

        var (start, end) = Entry(cff, strings, index);
        return System.Text.Encoding.Latin1.GetString(cff[start..end]);
    }

    private static (int Start, int End) FirstEntry(ReadOnlySpan<byte> cff, ref int pos)
    {
        var index = pos;
        if (Card16(cff, index) == 0)
        {
            throw new InvalidDataException("empty Top DICT INDEX");
        }

        SkipIndex(cff, ref pos);
        return Entry(cff, index, 0);
    }

    /// <summary>The byte range of one entry of the INDEX at <paramref name="index"/>.</summary>
    private static (int Start, int End) Entry(ReadOnlySpan<byte> cff, int index, int i)
    {
        var offSize = Byte(cff, index + 2);
        var offsets = index + 3;
        var count = Card16(cff, index);
        var data = offsets + ((count + 1L) * offSize) - 1;
        var start = data + Offset(cff, offsets + (i * offSize), offSize);
        var end = data + Offset(cff, offsets + ((i + 1) * offSize), offSize);
        if (start < 0 || end < start || end > cff.Length)
        {
            throw new InvalidDataException("bad INDEX offsets");
        }

        return ((int)start, (int)end);
    }

    private static void SkipIndex(ReadOnlySpan<byte> cff, ref int pos)
    {
        var count = Card16(cff, pos);
        if (count == 0)
        {
            pos += 2;
            return;
        }

        var offSize = Byte(cff, pos + 2);
        var offsets = pos + 3;
        var end = offsets + ((count + 1L) * offSize) - 1 + Offset(cff, offsets + (count * offSize), offSize);
        if (end > cff.Length || end < pos)
        {
            throw new InvalidDataException("bad INDEX");
        }

        pos = (int)end;
    }

    private static int Offset(ReadOnlySpan<byte> cff, int at, int size)
    {
        if (size is < 1 or > 4)
        {
            throw new InvalidDataException("bad offset size");
        }

        var value = 0L;
        foreach (var b in Slice(cff, at, size))
        {
            value = (value << 8) | b;
        }

        return value > int.MaxValue ? throw new InvalidDataException("offset too large") : (int)value;
    }

    private static double ReadOperand(ReadOnlySpan<byte> dict, ref int at)
    {
        var b0 = dict[at++];
        switch (b0)
        {
            case >= 32 and <= 246:
                return b0 - 139;
            case >= 247 and <= 250:
                return ((b0 - 247) * 256) + Byte(dict, at++) + 108;
            case >= 251 and <= 254:
                return (-(b0 - 251) * 256) - Byte(dict, at++) - 108;
            case 28:
                at += 2;
                return (short)Card16(dict, at - 2);
            case 29:
                at += 4;
                return BinaryPrimitives.ReadInt32BigEndian(Slice(dict, at - 4, 4));
            case 30:
                while (at < dict.Length)
                {
                    var b = dict[at++];
                    if ((b & 0x0F) == 0x0F || (b >> 4) == 0x0F)
                    {
                        break;
                    }
                }

                return 0;
            default:
                throw new InvalidDataException("bad DICT operand");
        }
    }

    private static int Byte(ReadOnlySpan<byte> data, int at) =>
        (uint)at < (uint)data.Length ? data[at] : throw new InvalidDataException("truncated CFF");

    private static int Card16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(Slice(data, at, 2));

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, int at, int length) =>
        at >= 0 && length >= 0 && at <= data.Length - length ? data.Slice(at, length) : throw new InvalidDataException("truncated CFF");
}
