using System.Text;
using Hypapdf.Internal;

namespace Hypapdf.Fonts;

/// <summary>
/// A parsed CMap: codespace ranges, code-to-Unicode mappings (ToUnicode CMaps) and code-to-CID mappings (encoding
/// CMaps). Ranges larger than 256 codes are kept as ranges instead of being expanded.
/// </summary>
internal sealed class CMap
{
    private const int MaxExpandedRange = 256;
    private const int MaxEntries = 1 << 20;

    private readonly List<CodespaceRange> _codespaces = [];
    private readonly Dictionary<int, string> _unicode = [];
    private readonly List<UnicodeRange> _unicodeRanges = [];
    private readonly Dictionary<int, int> _cids = [];
    private readonly List<CidRange> _cidRanges = [];
    private byte[]? _lengthByFirstByte;

    public int WMode { get; private set; }

    public string? UseCMap { get; private set; }

    public bool HasCodespaces => _codespaces.Count > 0;

    public bool HasUnicode => _unicode.Count > 0 || _unicodeRanges.Count > 0;

    public bool HasCids => _cids.Count > 0 || _cidRanges.Count > 0;

    public int MaxUnicodeCode { get; private set; } = -1;

    public static CMap Parse(ReadOnlySpan<byte> data)
    {
        var cmap = new CMap();
        var lexer = new Lexer(data);
        string? lastName = null;
        while (true)
        {
            var kind = lexer.Next();
            if (kind == TokenKind.End)
            {
                break;
            }

            if (kind == TokenKind.Name)
            {
                var name = NameTable.Decode(lexer.Token);
                if (name == "WMode")
                {
                    if (lexer.Next() == TokenKind.Integer)
                    {
                        cmap.WMode = (int)lexer.IntValue;
                    }
                }
                else
                {
                    lastName = name;
                }

                continue;
            }

            if (kind != TokenKind.Keyword)
            {
                continue;
            }

            var token = lexer.Token;
            if (token.SequenceEqual("begincodespacerange"u8))
            {
                cmap.ReadCodespaces(ref lexer);
            }
            else if (token.SequenceEqual("beginbfchar"u8))
            {
                cmap.ReadBfChars(ref lexer);
            }
            else if (token.SequenceEqual("beginbfrange"u8))
            {
                cmap.ReadBfRanges(ref lexer);
            }
            else if (token.SequenceEqual("begincidchar"u8))
            {
                cmap.ReadCidChars(ref lexer);
            }
            else if (token.SequenceEqual("begincidrange"u8))
            {
                cmap.ReadCidRanges(ref lexer);
            }
            else if (token.SequenceEqual("usecmap"u8) && lastName is not null)
            {
                cmap.UseCMap = lastName;
            }
        }

        return cmap;
    }

    /// <summary>The number of bytes of the code that starts with <paramref name="first"/>.</summary>
    public int CodeLength(byte first)
    {
        var table = _lengthByFirstByte ??= BuildLengthTable();
        return table[first];
    }

    public void AddCodespace(int length, uint low, uint high) => _codespaces.Add(new CodespaceRange(length, low, high));

    public string? Lookup(int code)
    {
        if (_unicode.TryGetValue(code, out var value))
        {
            return value;
        }

        foreach (var range in _unicodeRanges)
        {
            if (code >= range.Low && code <= range.High)
            {
                return Increment(range.Start, code - range.Low);
            }
        }

        return null;
    }

    public int? LookupCid(int code)
    {
        if (_cids.TryGetValue(code, out var cid))
        {
            return cid;
        }

        foreach (var range in _cidRanges)
        {
            if (code >= range.Low && code <= range.High)
            {
                return range.Cid + (code - range.Low);
            }
        }

        return null;
    }

    /// <summary>The explicitly mapped codes; ranges up to 256 codes are expanded into it.</summary>
    public IEnumerable<KeyValuePair<int, string>> ExplicitUnicode => _unicode;

    public void Merge(CMap parent)
    {
        if (_codespaces.Count == 0)
        {
            _codespaces.AddRange(parent._codespaces);
            _lengthByFirstByte = null;
        }

        foreach (var (code, cid) in parent._cids)
        {
            _cids.TryAdd(code, cid);
        }

        _cidRanges.AddRange(parent._cidRanges);
        foreach (var (code, text) in parent._unicode)
        {
            _unicode.TryAdd(code, text);
        }

        _unicodeRanges.AddRange(parent._unicodeRanges);
    }

    private static string Increment(string start, int offset)
    {
        if (offset == 0 || start.Length == 0)
        {
            return start;
        }

        var last = start[^1] + offset;
        if (start.Length >= 2 && char.IsHighSurrogate(start[^2]) && char.IsLowSurrogate(start[^1]))
        {
            var cp = char.ConvertToUtf32(start[^2], start[^1]) + offset;
            return cp <= 0x10FFFF ? string.Concat(start.AsSpan(0, start.Length - 2), char.ConvertFromUtf32(cp)) : start;
        }

        return last <= 0xFFFF ? string.Concat(start.AsSpan(0, start.Length - 1), ((char)last).ToString()) : start;
    }

    private static int ToCode(ReadOnlySpan<byte> hex, out int length)
    {
        Span<byte> bytes = stackalloc byte[8];
        var n = 0;
        var high = -1;
        foreach (var b in hex)
        {
            var v = Chars.HexValue(b);
            if (v < 0)
            {
                continue;
            }

            if (high < 0)
            {
                high = v;
            }
            else
            {
                if (n < bytes.Length)
                {
                    bytes[n] = (byte)((high << 4) | v);
                }

                n++;
                high = -1;
            }
        }

        if (high >= 0 && n < bytes.Length)
        {
            bytes[n++] = (byte)(high << 4);
        }

        length = Math.Clamp(n, 1, 4);
        var code = 0;
        for (var i = 0; i < Math.Min(n, 4); i++)
        {
            code = (code << 8) | bytes[i];
        }

        return code;
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> hex)
    {
        var bytes = Lexer.DecodeHex(hex);
        if (bytes.Length == 1)
        {
            return ((char)bytes[0]).ToString();
        }

        return Encoding.BigEndianUnicode.GetString(bytes, 0, bytes.Length & ~1);
    }

    private static string? Destination(ref Lexer lexer)
    {
        return lexer.Kind switch
        {
            TokenKind.HexString => DecodeUtf16(lexer.Token),
            TokenKind.Name => GlyphList.ToUnicode(NameTable.Decode(lexer.Token)),
            TokenKind.String => Encoding.Latin1.GetString(Lexer.DecodeLiteral(lexer.Token)),
            TokenKind.Integer => ((char)lexer.IntValue).ToString(),
            _ => null,
        };
    }

    private static bool IsEnd(ref Lexer lexer) => lexer.Kind is TokenKind.End || (lexer.Kind == TokenKind.Keyword && lexer.Token.StartsWith("end"u8));

    private byte[] BuildLengthTable()
    {
        var table = new byte[256];
        if (_codespaces.Count == 0)
        {
            Array.Fill(table, (byte)2);
            return table;
        }

        var minLength = 4;
        foreach (var range in _codespaces)
        {
            minLength = Math.Min(minLength, range.Length);
        }

        Array.Fill(table, (byte)minLength);
        for (var b = 0; b < 256; b++)
        {
            var best = 0;
            foreach (var range in _codespaces)
            {
                var shift = 8 * (range.Length - 1);
                var lowFirst = (range.Low >> shift) & 0xFF;
                var highFirst = (range.High >> shift) & 0xFF;
                if (b >= lowFirst && b <= highFirst && (best == 0 || range.Length < best))
                {
                    best = range.Length;
                }
            }

            if (best > 0)
            {
                table[b] = (byte)best;
            }
        }

        return table;
    }

    private void ReadCodespaces(ref Lexer lexer)
    {
        while (true)
        {
            lexer.Next();
            if (IsEnd(ref lexer) || lexer.Kind != TokenKind.HexString)
            {
                return;
            }

            var low = ToCode(lexer.Token, out var length);
            if (lexer.Next() != TokenKind.HexString)
            {
                return;
            }

            var high = ToCode(lexer.Token, out _);
            _codespaces.Add(new CodespaceRange(length, (uint)low, (uint)high));
            _lengthByFirstByte = null;
        }
    }

    private void ReadBfChars(ref Lexer lexer)
    {
        while (true)
        {
            lexer.Next();
            if (IsEnd(ref lexer) || lexer.Kind != TokenKind.HexString)
            {
                return;
            }

            var code = ToCode(lexer.Token, out _);
            lexer.Next();
            var text = Destination(ref lexer);
            if (text is not null && _unicode.Count < MaxEntries)
            {
                _unicode[code] = text;
                MaxUnicodeCode = Math.Max(MaxUnicodeCode, code);
            }
        }
    }

    private void ReadBfRanges(ref Lexer lexer)
    {
        while (true)
        {
            lexer.Next();
            if (IsEnd(ref lexer) || lexer.Kind != TokenKind.HexString)
            {
                return;
            }

            var low = ToCode(lexer.Token, out _);
            if (lexer.Next() != TokenKind.HexString)
            {
                return;
            }

            var high = ToCode(lexer.Token, out _);
            var kind = lexer.Next();
            if (high < low)
            {
                if (kind == TokenKind.ArrayStart)
                {
                    SkipArray(ref lexer);
                }

                continue;
            }

            if (kind == TokenKind.ArrayStart)
            {
                var code = low;
                while (true)
                {
                    lexer.Next();
                    if (lexer.Kind is TokenKind.ArrayEnd or TokenKind.End)
                    {
                        break;
                    }

                    var text = Destination(ref lexer);
                    if (text is not null && code <= high && _unicode.Count < MaxEntries)
                    {
                        _unicode[code] = text;
                        MaxUnicodeCode = Math.Max(MaxUnicodeCode, code);
                    }

                    code++;
                }

                continue;
            }

            var start = Destination(ref lexer);
            if (start is null)
            {
                continue;
            }

            MaxUnicodeCode = Math.Max(MaxUnicodeCode, high);
            if (high - low < MaxExpandedRange && _unicode.Count < MaxEntries)
            {
                for (var code = low; code <= high; code++)
                {
                    _unicode[code] = Increment(start, code - low);
                }
            }
            else
            {
                _unicodeRanges.Add(new UnicodeRange(low, high, start));
            }
        }
    }

    private void ReadCidChars(ref Lexer lexer)
    {
        while (true)
        {
            lexer.Next();
            if (IsEnd(ref lexer) || lexer.Kind != TokenKind.HexString)
            {
                return;
            }

            var code = ToCode(lexer.Token, out _);
            if (lexer.Next() != TokenKind.Integer)
            {
                return;
            }

            if (_cids.Count < MaxEntries)
            {
                _cids[code] = (int)lexer.IntValue;
            }
        }
    }

    private void ReadCidRanges(ref Lexer lexer)
    {
        while (true)
        {
            lexer.Next();
            if (IsEnd(ref lexer) || lexer.Kind != TokenKind.HexString)
            {
                return;
            }

            var low = ToCode(lexer.Token, out _);
            if (lexer.Next() != TokenKind.HexString)
            {
                return;
            }

            var high = ToCode(lexer.Token, out _);
            if (lexer.Next() != TokenKind.Integer)
            {
                return;
            }

            if (high >= low)
            {
                _cidRanges.Add(new CidRange(low, high, (int)lexer.IntValue));
            }
        }
    }

    private static void SkipArray(ref Lexer lexer)
    {
        while (lexer.Next() is not (TokenKind.ArrayEnd or TokenKind.End))
        {
        }
    }

    private readonly record struct CodespaceRange(int Length, uint Low, uint High);

    private readonly record struct UnicodeRange(int Low, int High, string Start);

    private readonly record struct CidRange(int Low, int High, int Cid);
}
