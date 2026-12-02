using System.Collections.Concurrent;
using System.Text;
using Hypapdf.Filters;
using Hypapdf.Internal;

namespace Hypapdf.Fonts;

internal sealed partial class PdfFont
{
    private const int SymbolicFlag = 4;
    private const int MaxWidthEntries = 1 << 20;

    private PdfFont(PdfDictionary dict, ObjectStore store, bool composite)
    {
        Name = StandardFontMetrics.StripSubset(dict.GetName(PdfName.BaseFont)?.Value ?? string.Empty);
        Composite = composite;
        var toUnicode = dict.Get(PdfName.ToUnicode);
        _toUnicode = LoadCMap(toUnicode, store);
        var descendantFont = composite ? dict.GetArray(PdfName.DescendantFonts)?.Get(0) as PdfDictionary : null;
        LoadVerticalMetrics((descendantFont ?? dict).GetDictionary(PdfName.FontDescriptor));
        _identityToUnicode = toUnicode is PdfName { Value: "Identity-H" or "Identity-V" or "Identity" };
        SizeScale = 1;
        if (!composite)
        {
            LoadSimple(dict, store);
            SizeScale = dict.IsType(PdfName.Subtype, PdfName.Type3) ? Type3SizeScale(dict) : 1;
            if (SizeScale <= 0.01 || SizeScale > 100 || !double.IsFinite(SizeScale))
            {
                SizeScale = 1;
            }

            return;
        }

        var descendant = (dict.GetArray(PdfName.DescendantFonts)?.Get(0) as PdfDictionary) ?? PdfDictionary.Empty;
        var encoding = dict.Get(PdfName.Encoding);
        var encodingName = (encoding as PdfName)?.Value ?? string.Empty;
        if (encoding is PdfStream cmapStream)
        {
            _encodingCMap = LoadCMap(cmapStream, store);
            encodingName = _encodingCMap?.UseCMap ?? string.Empty;
            if (_encodingCMap is not null && !_encodingCMap.HasCodespaces && IsIdentity(encodingName))
            {
                _encodingCMap.AddCodespace(2, 0, 0xFFFF);
            }

            Vertical = _encodingCMap?.WMode == 1 || cmapStream.Dictionary.GetInteger(PdfName.WMode, 0) == 1;
        }

        Vertical |= encodingName.EndsWith("-V", StringComparison.Ordinal);
        if (_encodingCMap is not null && _encodingCMap.HasCodespaces)
        {
            _codeKind = CodeKind.CMap;
            _identityCid = !_encodingCMap.HasCids && IsIdentity(encodingName);
        }
        else
        {
            _codeKind = PredefinedCodeKind(encodingName, out var codePage);
            _identityCid = _codeKind == CodeKind.Double;
            if (codePage > 0)
            {
                _legacyEncoding = LegacyEncoding(codePage);
                _legacyCache = new ConcurrentDictionary<int, string>();
            }
        }

        if (_toUnicode is null && !_identityToUnicode && _codeKind is CodeKind.Double or CodeKind.CMap)
        {
            LoadGlyphUnicode(descendant, store, out _glyphUnicode, out _cidToGid);
            if (_codeKind == CodeKind.CMap || IsIdentity(encodingName))
            {
                var ordering = descendant.GetDictionary(PdfName.CIDSystemInfo)?.GetText("Ordering");
                _collection = CidToUnicode.IsCollection(ordering) ? ordering : null;
            }
        }

        _defaultWidth = descendant.GetNumber(PdfName.DW, 1000) / 1000;
        LoadCidWidths(descendant.GetArray(PdfName.W), out _cidWidths, out _denseCidWidths);
        SpaceWidth = _defaultWidth / 4;
        if (_toUnicode is not null && _toUnicode.MaxUnicodeCode is >= 0 and < DenseLimit)
        {
            _denseUnicode = new string?[_toUnicode.MaxUnicodeCode + 1];
            foreach (var (code, text) in _toUnicode.ExplicitUnicode)
            {
                if ((uint)code < (uint)_denseUnicode.Length)
                {
                    _denseUnicode[code] = Ligatures.Expand(text);
                }
            }
        }
    }

    private static void LoadGlyphUnicode(PdfDictionary cidFont, ObjectStore store, out Dictionary<int, string>? glyphUnicode, out ushort[]? cidToGid)
    {
        glyphUnicode = null;
        cidToGid = null;
        var file = cidFont.GetDictionary(PdfName.FontDescriptor)?.GetStream(PdfName.FontFile2);
        if (file is null)
        {
            return;
        }

        try
        {
            using (var program = StreamDecoder.DecodePooled(file, store))
            {
                glyphUnicode = TrueTypeCmap.GlyphToUnicode(program.Memory.Span);
            }

            if (cidFont.Get(PdfName.CIDToGIDMap) is PdfStream map)
            {
                using var decoded = StreamDecoder.DecodePooled(map, store);
                var bytes = decoded.Memory.Span;
                cidToGid = new ushort[bytes.Length / 2];
                for (var i = 0; i < cidToGid.Length; i++)
                {
                    cidToGid[i] = (ushort)((bytes[2 * i] << 8) | bytes[(2 * i) + 1]);
                }
            }
        }
        catch (PdfFormatException)
        {
            glyphUnicode = null;
        }
    }

    private void LoadVerticalMetrics(PdfDictionary? descriptor)
    {
        if (descriptor is null)
        {
            return;
        }

        var ascent = descriptor.GetNumber("Ascent", 0) / 1000;
        var descent = descriptor.GetNumber("Descent", 0) / 1000;
        if (ascent is > 0.4 and < 1.5)
        {
            Ascent = ascent;
        }

        if (descent is < 0 and > -0.6)
        {
            Descent = descent;
        }
    }

    private static double Type3SizeScale(PdfDictionary dict)
    {
        var d = Math.Abs(Matrix.FromArray(dict.GetArray(PdfName.FontMatrix)).D);
        var bbox = PdfRectangle.FromArray(dict.GetArray("FontBBox"));
        return bbox is { } b ? b.Height * d : d * 1000;
    }

    private static bool IsIdentity(string name) => name is "Identity-H" or "Identity-V" or "";

    private static CodeKind PredefinedCodeKind(string name, out int codePage)
    {
        codePage = 0;
        if (name.Contains("UCS2", StringComparison.Ordinal) || name.Contains("UTF16", StringComparison.Ordinal))
        {
            return CodeKind.Utf16;
        }

        if (name.Contains("RKSJ", StringComparison.Ordinal))
        {
            codePage = 932;
            return CodeKind.ShiftJis;
        }

        if (name.StartsWith("GB", StringComparison.Ordinal))
        {
            codePage = 936;
            return name.Contains("EUC", StringComparison.Ordinal) ? CodeKind.Euc : CodeKind.Gbk;
        }

        if (name.StartsWith("KSC", StringComparison.Ordinal) || name.StartsWith("UHC", StringComparison.Ordinal))
        {
            codePage = 949;
            return name.Contains("EUC", StringComparison.Ordinal) ? CodeKind.Euc : CodeKind.Gbk;
        }

        if (name.StartsWith("B5", StringComparison.Ordinal) || name.StartsWith("ETen", StringComparison.Ordinal) || name.StartsWith("HKscs", StringComparison.Ordinal))
        {
            codePage = 950;
            return CodeKind.Gbk;
        }

        if (name is "H" or "V")
        {
            codePage = 20932;
            return CodeKind.Jis;
        }

        if (name is "EUC-H" or "EUC-V")
        {
            codePage = 20932;
            return CodeKind.Euc;
        }

        return CodeKind.Double;
    }

    private static Encoding? LegacyEncoding(int codePage)
    {
        try
        {
            System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(codePage);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static CMap? LoadCMap(PdfObject? obj, ObjectStore store)
    {
        if (obj is not PdfStream stream)
        {
            return null;
        }

        try
        {
            CMap cmap;
            using (var decoded = StreamDecoder.DecodePooled(stream, store))
            {
                cmap = CMap.Parse(decoded.Memory.Span);
            }

            if (stream.Dictionary.Get(PdfName.UseCMap) is PdfStream parent && !ReferenceEquals(parent, stream))
            {
                var parentMap = LoadCMap(parent, store);
                if (parentMap is not null)
                {
                    cmap.Merge(parentMap);
                }
            }

            return cmap;
        }
        catch (PdfFormatException)
        {
            return null;
        }
    }

    private static void LoadCidWidths(PdfArray? w, out Dictionary<int, double>? map, out double[]? dense)
    {
        map = null;
        dense = null;
        if (w is null)
        {
            return;
        }

        var widths = new Dictionary<int, double>();
        var i = 0;
        while (i < w.Count && widths.Count < MaxWidthEntries)
        {
            var first = w.Get(i);
            if (!first.IsNumber || i + 1 >= w.Count)
            {
                break;
            }

            var start = (int)first.NumberValue;
            var next = w.Get(i + 1);
            if (next is PdfArray list)
            {
                for (var k = 0; k < list.Count && widths.Count < MaxWidthEntries; k++)
                {
                    widths[start + k] = list.GetNumber(k) / 1000;
                }

                i += 2;
            }
            else if (next.IsNumber && i + 2 < w.Count)
            {
                var end = (int)next.NumberValue;
                var value = w.GetNumber(i + 2) / 1000;
                for (var cid = start; cid <= end && widths.Count < MaxWidthEntries; cid++)
                {
                    widths[cid] = value;
                }

                i += 3;
            }
            else
            {
                break;
            }
        }

        var max = widths.Count == 0 ? -1 : widths.Keys.Max();
        if (max is >= 0 and < DenseLimit)
        {
            dense = new double[max + 1];
            Array.Fill(dense, double.NaN);
            foreach (var (cid, value) in widths)
            {
                if (cid >= 0)
                {
                    dense[cid] = value;
                }
            }

            return;
        }

        map = widths;
    }

    private void LoadSimple(PdfDictionary dict, ObjectStore store)
    {
        var descriptor = dict.GetDictionary(PdfName.FontDescriptor);
        var flags = descriptor?.GetInteger(PdfName.Flags, 0) ?? 0;
        var subtype = dict.GetName(PdfName.Subtype);
        var standard = StandardFontMetrics.Normalize(Name);
        var isSymbolFont = standard is "Symbol" or "ZapfDingbats";
        var symbolic = (flags & SymbolicFlag) != 0 || isSymbolFont;

        var names = new string?[256];
        var encoding = dict.Get(PdfName.Encoding);
        var baseEncoding = (encoding as PdfName)?.Value ?? (encoding as PdfDictionary)?.GetName(PdfName.BaseEncoding)?.Value;
        var baseTable = Encodings.ByName(baseEncoding);
        if (baseTable is null)
        {
            var builtIn = descriptor is null ? null
                : Type1Encoding(descriptor.GetStream(PdfName.FontFile), store) ?? CffBuiltInEncoding(descriptor.GetStream(PdfName.FontFile3), store);
            baseTable = builtIn
                ?? (standard == "Symbol" ? Encodings.Symbol
                    : standard == "ZapfDingbats" ? Encodings.ZapfDingbats
                    : subtype == PdfName.TrueType ? Encodings.WinAnsi
                    : symbolic && descriptor?.GetStream(PdfName.FontFile) is null && descriptor?.GetStream(PdfName.FontFile3) is null && standard is null ? null
                    : Encodings.Standard);
        }

        if (baseTable is not null)
        {
            Array.Copy(baseTable, names, 256);
        }

        if ((encoding as PdfDictionary)?.GetArray(PdfName.Differences) is { } differences)
        {
            var code = 0;
            for (var i = 0; i < differences.Count; i++)
            {
                var item = differences.Get(i);
                if (item.IsNumber)
                {
                    code = (int)item.NumberValue;
                }
                else if (item is PdfName glyph)
                {
                    if ((uint)code < 256)
                    {
                        names[code] = glyph.Value;
                    }

                    code++;
                }
            }
        }

        var dingbats = standard == "ZapfDingbats";
        for (var code = 0; code < 256; code++)
        {
            string? text = null;
            if (_identityToUnicode)
            {
                text = code >= 32 ? CachedChar(code) : null;
            }
            else if (_toUnicode is not null)
            {
                text = _toUnicode.Lookup(code);
            }

            if (text is null && names[code] is { } glyphName)
            {
                text = GlyphList.ToUnicode(glyphName, dingbats) ?? NumberedGlyph(glyphName);
            }

            if (text is null && baseTable is null && code >= 32)
            {
                text = CachedChar(code);
            }

            if (text is null && code >= 32 && names[code] is null)
            {
                var fallbackName = Encodings.WinAnsi[code];
                text = fallbackName is null ? null : GlyphList.ToUnicode(fallbackName);
            }

            text = Ligatures.Expand(text);
            _simpleUnicode[code] = text is { Length: 1 } ? CachedChar(text[0]) : text;
        }

        LoadSimpleWidths(dict, descriptor, standard, names);
    }

    /// <summary>Names such as a65, g67 or cid68, which some producers use for the code itself.</summary>
    private static string? NumberedGlyph(string name)
    {
        var digits = 0;
        while (digits < name.Length && char.IsAsciiDigit(name[name.Length - 1 - digits]))
        {
            digits++;
        }

        var prefix = name.Length - digits;
        if (digits is < 2 or > 3 || prefix is < 1 or > 3 || !name.AsSpan(0, prefix).ToString().All(char.IsAsciiLetter))
        {
            return null;
        }

        var code = int.Parse(name.AsSpan(prefix), System.Globalization.CultureInfo.InvariantCulture);
        return code is >= 32 and <= 255 and not (>= 127 and < 160) ? CachedChar(code) : null;
    }

    private void LoadSimpleWidths(PdfDictionary dict, PdfDictionary? descriptor, string? standard, string?[] names)
    {
        var scale = 0.001;
        if (dict.IsType(PdfName.Subtype, PdfName.Type3))
        {
            scale = Matrix.FromArray(dict.GetArray(PdfName.FontMatrix)).A;
            if (!double.IsFinite(scale) || scale == 0)
            {
                scale = 0.001;
            }
        }

        var missing = descriptor?.GetNumber(PdfName.MissingWidth, double.NaN) ?? double.NaN;
        var widths = dict.GetArray(PdfName.Widths);
        var hasWidths = widths is not null && widths.Count > 0;
        var avg = descriptor?.GetNumber("AvgWidth", 0) ?? 0;
        var fallback = !double.IsNaN(missing) && missing > 0 ? missing : avg > 0 ? avg : 500;
        var first = (int)dict.GetInteger(PdfName.FirstChar, 0);
        for (var code = 0; code < 256; code++)
        {
            double width;
            if (hasWidths)
            {
                var index = code - first;
                var entry = (uint)index < (uint)widths!.Count ? widths.Get(index) : null;
                width = entry is { IsNumber: true } ? entry.NumberValue : double.IsNaN(missing) ? 0 : missing;
            }
            else if (standard is not null && names[code] is { } glyph && StandardFontMetrics.Width(standard, glyph) is { } w)
            {
                width = w;
            }
            else
            {
                width = fallback;
            }

            _simpleWidths[code] = width * scale;
        }

        var space = _simpleWidths[32];
        SpaceWidth = space > 0 ? space : 0.25;
    }

    /// <summary>The built-in encoding of an embedded CFF font program (Type1C or OpenType), or null.</summary>
    private static string?[]? CffBuiltInEncoding(PdfStream? fontFile, ObjectStore store)
    {
        if (fontFile is null)
        {
            return null;
        }

        try
        {
            using var decoded = StreamDecoder.DecodePooled(fontFile, store);
            return CffEncoding.Read(decoded.Memory.Span);
        }
        catch (PdfFormatException)
        {
            return null;
        }
    }

    /// <summary>The built-in encoding of an embedded Type 1 font program (<c>dup code /name put</c>), or null.</summary>
    private static string?[]? Type1Encoding(PdfStream? fontFile, ObjectStore store)
    {
        if (fontFile is null)
        {
            return null;
        }

        PooledData decoded;
        try
        {
            decoded = StreamDecoder.DecodePooled(fontFile, store);
        }
        catch (PdfFormatException)
        {
            return null;
        }

        using var owner = decoded;
        var data = decoded.Memory.Span;

        var clear = (int)fontFile.Dictionary.GetInteger("Length1", data.Length);
        data = data[..Math.Clamp(clear, 0, data.Length)];
        var at = data.IndexOf("/Encoding"u8);
        if (at < 0)
        {
            return null;
        }

        data = data[(at + 9)..];
        var lexer = new Lexer(data);
        lexer.Next();
        if (lexer.Kind == TokenKind.Keyword && lexer.Token.SequenceEqual("StandardEncoding"u8))
        {
            return Encodings.Standard;
        }

        var names = new string?[256];
        var found = false;
        var limit = Math.Min(data.Length, 64 * 1024);
        while (lexer.Position < limit)
        {
            var kind = lexer.Next();
            if (kind == TokenKind.End || (kind == TokenKind.Keyword && (lexer.Token.SequenceEqual("readonly"u8) || lexer.Token.SequenceEqual("def"u8))))
            {
                break;
            }

            if (kind != TokenKind.Keyword || !lexer.Token.SequenceEqual("dup"u8))
            {
                continue;
            }

            if (lexer.Next() != TokenKind.Integer)
            {
                continue;
            }

            var code = lexer.IntValue;
            if (lexer.Next() != TokenKind.Name)
            {
                continue;
            }

            if (code is >= 0 and < 256)
            {
                names[code] = NameTable.Decode(lexer.Token);
                found = true;
            }
        }

        return found ? names : null;
    }
}
