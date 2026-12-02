using System.Collections.Concurrent;
using System.Text;
using Hypapdf.Internal;

namespace Hypapdf.Fonts;

/// <summary>
/// What text extraction needs from a font: splitting strings into codes, the Unicode text and the advance width of
/// each code. Everything is computed once per font dictionary.
/// </summary>
internal sealed partial class PdfFont
{
    private const int DenseLimit = 0x10000;

    private readonly string?[] _simpleUnicode = new string?[256];
    private readonly double[] _simpleWidths = new double[256];
    private readonly CMap? _encodingCMap;
    private readonly CMap? _toUnicode;
    private readonly CodeKind _codeKind;
    private readonly string?[]? _denseUnicode;
    private readonly Dictionary<int, double>? _cidWidths;
    private readonly double[]? _denseCidWidths;
    private readonly double _defaultWidth;
    private readonly Encoding? _legacyEncoding;
    private readonly bool _identityCid;
    private readonly bool _identityToUnicode;
    private readonly Dictionary<int, string>? _glyphUnicode;
    private readonly ushort[]? _cidToGid;
    private readonly string? _collection;
    private CidToUnicode? _collectionTable;
    private readonly ConcurrentDictionary<int, string>? _legacyCache;

    private PdfFont(string name)
    {
        Name = name;
        Composite = false;
        SizeScale = 1;
        Fill();
    }

    private enum CodeKind : byte
    {
        Single,
        Double,
        CMap,
        Utf16,
        ShiftJis,
        Euc,
        Gbk,
        Jis,
    }

    public static PdfFont Fallback { get; } = new(string.Empty);

    public string Name { get; }

    public bool Composite { get; }

    public bool Vertical { get; }

    /// <summary>Converts a glyph-space height of 1 em to text space (1 for all but Type 3 fonts).</summary>
    public double SizeScale { get; }

    public double SpaceWidth { get; private set; }

    /// <summary>The height above the baseline, as a fraction of the font size (from the font descriptor, or 0.8).</summary>
    public double Ascent { get; private set; } = 0.8;

    /// <summary>The depth below the baseline as a negative fraction of the font size (from the font descriptor, or -0.2).</summary>
    public double Descent { get; private set; } = -0.2;

    /// <summary>The advance of each code of a simple font, in text space units.</summary>
    public double[] SimpleWidths => _simpleWidths;

    /// <summary>The Unicode text of each code of a simple font; null where it maps to nothing.</summary>
    public string?[] SimpleUnicode => _simpleUnicode;

    public static PdfFont Create(PdfDictionary dict, ObjectStore store)
    {
        try
        {
            return dict.IsType(PdfName.Subtype, PdfName.Type0) ? new PdfFont(dict, store, composite: true) : new PdfFont(dict, store, composite: false);
        }
        catch (PdfException)
        {
            return Fallback;
        }
    }

    /// <summary>Reads the next character code; advances <paramref name="pos"/>.</summary>
    public int NextCode(ReadOnlySpan<byte> s, ref int pos, out int length)
    {
        var b = s[pos];
        switch (_codeKind)
        {
            case CodeKind.Single:
                pos++;
                length = 1;
                return b;
            case CodeKind.Double:
            case CodeKind.Utf16:
            case CodeKind.Jis:
                length = 2;
                break;
            case CodeKind.CMap:
                length = _encodingCMap!.CodeLength(b);
                break;
            case CodeKind.ShiftJis:
                length = b is >= 0x81 and <= 0x9F or >= 0xE0 and <= 0xFC ? 2 : 1;
                break;
            case CodeKind.Euc:
                length = b is >= 0xA1 and <= 0xFE ? 2 : b == 0x8E ? 2 : 1;
                break;
            default:
                length = b >= 0x81 ? 2 : 1;
                break;
        }

        if (pos + length > s.Length)
        {
            length = s.Length - pos;
        }

        var code = 0;
        for (var i = 0; i < length; i++)
        {
            code = (code << 8) | s[pos + i];
        }

        pos += length;
        return code;
    }

    /// <summary>The Unicode text of a code; empty if the font maps it to nothing.</summary>
    public string ToUnicode(int code)
    {
        if (!Composite)
        {
            return _simpleUnicode[code & 0xFF] ?? string.Empty;
        }

        if (_denseUnicode is not null && (uint)code < (uint)_denseUnicode.Length)
        {
            var dense = _denseUnicode[code];
            if (dense is not null)
            {
                return dense;
            }
        }

        if (_identityToUnicode)
        {
            return code is >= 0xD800 and <= 0xDFFF ? string.Empty : CachedChar(code);
        }

        var mapped = _toUnicode?.Lookup(code);
        if (mapped is not null)
        {
            return Ligatures.Expand(mapped)!;
        }

        return _codeKind switch
        {
            CodeKind.Utf16 => code is >= 0xD800 and <= 0xDFFF ? string.Empty : CachedChar(code),
            CodeKind.ShiftJis or CodeKind.Euc or CodeKind.Gbk when _legacyEncoding is not null => LegacyDecode(code),
            CodeKind.Jis when _legacyEncoding is not null => LegacyDecode(code | 0x8080),
            _ => GlyphUnicode(code),
        };
    }

    /// <summary>The horizontal advance of a code in text space units (1 = the font size).</summary>
    public double Width(int code)
    {
        if (!Composite)
        {
            return _simpleWidths[code & 0xFF];
        }

        var cid = CidOf(code);
        if (_denseCidWidths is not null)
        {
            var w = (uint)cid < (uint)_denseCidWidths.Length ? _denseCidWidths[cid] : double.NaN;
            return double.IsNaN(w) ? _defaultWidth : w;
        }

        return _cidWidths is not null && _cidWidths.TryGetValue(cid, out var width) ? width : _defaultWidth;
    }

    private static string CachedChar(int code) => CharStrings.Get(code);

    private string GlyphUnicode(int code)
    {
        var cid = CidOf(code);
        if (_glyphUnicode is not null)
        {
            var gid = _cidToGid is null ? cid : (uint)cid < (uint)_cidToGid.Length ? _cidToGid[cid] : 0;
            if (_glyphUnicode.TryGetValue(gid, out var text))
            {
                return text;
            }
        }

        if (_collection is null)
        {
            return string.Empty;
        }

        _collectionTable ??= CidToUnicode.ForOrdering(_collection);
        return _collectionTable?.Lookup(cid) ?? string.Empty;
    }

    private int CidOf(int code)
    {
        if (_identityCid || _encodingCMap is null)
        {
            return code;
        }

        return _encodingCMap.LookupCid(code) ?? 0;
    }

    private string LegacyDecode(int code)
    {
        return _legacyCache!.GetOrAdd(code, static (c, encoding) =>
        {
            Span<byte> bytes = stackalloc byte[2];
            var n = 0;
            if (c > 0xFF)
            {
                bytes[n++] = (byte)(c >> 8);
            }

            bytes[n++] = (byte)c;
            return encoding.GetString(bytes[..n]);
        }, _legacyEncoding!);
    }

    private void Fill()
    {
        for (var i = 0; i < 256; i++)
        {
            _simpleUnicode[i] = i >= 32 ? CachedChar(i) : null;
            _simpleWidths[i] = 0.5;
        }

        SpaceWidth = 0.25;
    }
}

internal static class CharStrings
{
    private static readonly string[] Strings = Create();

    public static string Get(int code) => (uint)code < (uint)Strings.Length ? Strings[code] : ((char)code).ToString();

    private static string[] Create()
    {
        var strings = new string[0x3000];
        for (var i = 0; i < strings.Length; i++)
        {
            strings[i] = ((char)i).ToString();
        }

        return strings;
    }
}

internal static class Ligatures
{
    private static readonly string[] Expansions = ["ff", "fi", "fl", "ffi", "ffl", "st", "st"];

    /// <summary>Replaces a single Latin ligature character (U+FB00 to U+FB06) by its letters.</summary>
    public static string? Expand(string? text) =>
        text is { Length: 1 } && text[0] is >= '\uFB00' and <= '\uFB06' ? Expansions[text[0] - '\uFB00'] : text;
}
