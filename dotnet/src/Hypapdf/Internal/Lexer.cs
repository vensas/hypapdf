using System.Runtime.CompilerServices;

namespace Hypapdf.Internal;

internal enum TokenKind : byte
{
    End,
    Integer,
    Real,
    Name,
    String,
    HexString,
    ArrayStart,
    ArrayEnd,
    DictStart,
    DictEnd,
    Keyword,
    BraceOpen,
    BraceClose,
}

internal static class Chars
{
    private const byte Whitespace = 1;
    private const byte Delimiter = 2;

    public static ReadOnlySpan<byte> Classes =>
    [
        1, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 1, 1, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        1, 0, 0, 0, 0, 2, 0, 0, 2, 2, 0, 0, 0, 0, 0, 2,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsWhitespace(byte b) => Classes[b] == Whitespace;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsDelimiter(byte b) => Classes[b] == Delimiter;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsRegular(byte b) => Classes[b] == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsDigit(byte b) => (uint)(b - '0') <= 9;

    public static int HexValue(byte b)
    {
        if ((uint)(b - '0') <= 9)
        {
            return b - '0';
        }

        var lower = b | 0x20;
        return (uint)(lower - 'a') <= 5 ? lower - 'a' + 10 : -1;
    }
}

/// <summary>Splits PDF syntax into tokens. Numbers are parsed in place; other tokens are described by their span.</summary>
internal ref struct Lexer
{
    private static ReadOnlySpan<double> Pow10 =>
    [
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18,
    ];

    private readonly ReadOnlySpan<byte> _data;

    public Lexer(ReadOnlySpan<byte> data, int position = 0)
    {
        _data = data;
        Position = position;
    }

    public int Position;
    public TokenKind Kind;
    public int TokenStart;
    public int TokenLength;
    public long IntValue;
    public double RealValue;

    public readonly ReadOnlySpan<byte> Data => _data;

    public readonly ReadOnlySpan<byte> Token => _data.Slice(TokenStart, TokenLength);

    public readonly bool IsKeyword(ReadOnlySpan<byte> keyword) => Kind == TokenKind.Keyword && Token.SequenceEqual(keyword);

    public readonly double Number => Kind == TokenKind.Integer ? IntValue : RealValue;

    public void SkipWhitespace()
    {
        var data = _data;
        var pos = Position;
        while ((uint)pos < (uint)data.Length)
        {
            var b = data[pos];
            if (Chars.IsWhitespace(b))
            {
                pos++;
            }
            else if (b == '%')
            {
                while ((uint)pos < (uint)data.Length && data[pos] != '\n' && data[pos] != '\r')
                {
                    pos++;
                }
            }
            else
            {
                break;
            }
        }

        Position = pos;
    }

    public TokenKind Next()
    {
        var data = _data;
        while (true)
        {
            var pos = Position;
            while ((uint)pos < (uint)data.Length && Chars.IsWhitespace(data[pos]))
            {
                pos++;
            }

            if ((uint)pos < (uint)data.Length && data[pos] == '%')
            {
                Position = pos;
                SkipWhitespace();
                pos = Position;
            }

            if (pos >= data.Length)
            {
                TokenStart = pos;
                TokenLength = 0;
                return Kind = TokenKind.End;
            }

            var c = data[pos];
            switch (c)
            {
                case (byte)'/':
                {
                    var end = pos + 1;
                    while (end < data.Length && Chars.IsRegular(data[end]))
                    {
                        end++;
                    }

                    SetToken(pos + 1, end - pos - 1, end);
                    return Kind = TokenKind.Name;
                }

                case (byte)'(':
                {
                    var end = FindStringEnd(data, pos + 1);
                    SetToken(pos + 1, end - pos - 1, Math.Min(end + 1, data.Length));
                    return Kind = TokenKind.String;
                }

                case (byte)'<':
                    if (pos + 1 < data.Length && data[pos + 1] == '<')
                    {
                        SetToken(pos, 2, pos + 2);
                        return Kind = TokenKind.DictStart;
                    }
                    else
                    {
                        var end = pos + 1;
                        while (end < data.Length && (Chars.HexValue(data[end]) >= 0 || Chars.IsWhitespace(data[end])))
                        {
                            end++;
                        }

                        var next = end < data.Length && data[end] == '>' ? end + 1 : end;
                        SetToken(pos + 1, end - pos - 1, next);
                        return Kind = TokenKind.HexString;
                    }

                case (byte)'>':
                    if (pos + 1 < data.Length && data[pos + 1] == '>')
                    {
                        SetToken(pos, 2, pos + 2);
                        return Kind = TokenKind.DictEnd;
                    }

                    Position = pos + 1;
                    continue;
                case (byte)'[':
                    SetToken(pos, 1, pos + 1);
                    return Kind = TokenKind.ArrayStart;
                case (byte)']':
                    SetToken(pos, 1, pos + 1);
                    return Kind = TokenKind.ArrayEnd;
                case (byte)'{':
                    SetToken(pos, 1, pos + 1);
                    return Kind = TokenKind.BraceOpen;
                case (byte)'}':
                    SetToken(pos, 1, pos + 1);
                    return Kind = TokenKind.BraceClose;
                case (byte)')':
                    Position = pos + 1;
                    continue;
                default:
                {
                    if ((Chars.IsDigit(c) || c is (byte)'-' or (byte)'.') && TryFastNumber(data, pos))
                    {
                        return Kind;
                    }

                    var end = pos + 1;
                    while (end < data.Length && Chars.IsRegular(data[end]))
                    {
                        end++;
                    }

                    SetToken(pos, end - pos, end);
                    if (Chars.IsDigit(c) || c is (byte)'-' or (byte)'+' or (byte)'.')
                    {
                        return Kind = ParseNumber(data.Slice(pos, end - pos));
                    }

                    return Kind = TokenKind.Keyword;
                }
            }
        }
    }

    /// <summary>Parses an unsigned decimal integer at the position, after whitespace; -1 if there is none.</summary>
    public long ReadUnsigned()
    {
        SkipWhitespace();
        var data = _data;
        var pos = Position;
        long value = 0;
        var start = pos;
        while (pos < data.Length && Chars.IsDigit(data[pos]) && pos - start < 18)
        {
            value = (value * 10) + (data[pos] - '0');
            pos++;
        }

        if (pos == start)
        {
            return -1;
        }

        Position = pos;
        return value;
    }

    public static int FindStringEnd(ReadOnlySpan<byte> data, int start)
    {
        var depth = 1;
        var i = start;
        while (i < data.Length)
        {
            var rest = data[i..];
            var next = rest.IndexOfAny((byte)'(', (byte)')', (byte)'\\');
            if (next < 0)
            {
                return data.Length;
            }

            i += next;
            switch (data[i])
            {
                case (byte)'\\':
                    i += 2;
                    continue;
                case (byte)'(':
                    depth++;
                    break;
                default:
                    if (--depth == 0)
                    {
                        return i;
                    }

                    break;
            }

            i++;
        }

        return data.Length;
    }

    /// <summary>Decodes the escapes and line ends of a literal string body.</summary>
    public static byte[] DecodeLiteral(ReadOnlySpan<byte> raw)
    {
        if (raw.IndexOfAny((byte)'\\', (byte)'\r') < 0)
        {
            return raw.ToArray();
        }

        var result = new byte[raw.Length];
        var n = DecodeLiteral(raw, result);
        return n == result.Length ? result : result.AsSpan(0, n).ToArray();
    }

    /// <summary>Decodes a literal string body into <paramref name="result"/>, which must be at least as long as <paramref name="raw"/>; returns the decoded length.</summary>
    public static int DecodeLiteral(ReadOnlySpan<byte> raw, Span<byte> result)
    {
        var n = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var b = raw[i];
            if (b == '\r')
            {
                result[n++] = (byte)'\n';
                if (i + 1 < raw.Length && raw[i + 1] == '\n')
                {
                    i++;
                }

                continue;
            }

            if (b != '\\')
            {
                result[n++] = b;
                continue;
            }

            if (++i >= raw.Length)
            {
                break;
            }

            b = raw[i];
            switch (b)
            {
                case (byte)'n': result[n++] = (byte)'\n'; break;
                case (byte)'r': result[n++] = (byte)'\r'; break;
                case (byte)'t': result[n++] = (byte)'\t'; break;
                case (byte)'b': result[n++] = (byte)'\b'; break;
                case (byte)'f': result[n++] = (byte)'\f'; break;
                case (byte)'\r':
                    if (i + 1 < raw.Length && raw[i + 1] == '\n')
                    {
                        i++;
                    }

                    break;
                case (byte)'\n':
                    break;
                case >= (byte)'0' and <= (byte)'7':
                {
                    var value = b - '0';
                    for (var k = 0; k < 2 && i + 1 < raw.Length && (uint)(raw[i + 1] - '0') <= 7; k++)
                    {
                        value = (value << 3) + (raw[++i] - '0');
                    }

                    result[n++] = (byte)value;
                    break;
                }

                default:
                    result[n++] = b;
                    break;
            }
        }

        return n;
    }

    public static byte[] DecodeHex(ReadOnlySpan<byte> raw)
    {
        var result = new byte[(raw.Length + 1) / 2];
        var n = 0;
        var high = -1;
        foreach (var b in raw)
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
                result[n++] = (byte)((high << 4) | v);
                high = -1;
            }
        }

        if (high >= 0)
        {
            result[n++] = (byte)(high << 4);
        }

        return n == result.Length ? result : result.AsSpan(0, n).ToArray();
    }

    /// <summary>Decodes <c>#xx</c> escapes of a name body into <paramref name="buffer"/>; returns the decoded length.</summary>
    public static int DecodeName(ReadOnlySpan<byte> raw, Span<byte> buffer)
    {
        var n = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var b = raw[i];
            if (b == '#' && i + 2 < raw.Length)
            {
                var h = Chars.HexValue(raw[i + 1]);
                var l = Chars.HexValue(raw[i + 2]);
                if (h >= 0 && l >= 0)
                {
                    buffer[n++] = (byte)((h << 4) | l);
                    i += 2;
                    continue;
                }
            }

            buffer[n++] = b;
        }

        return n;
    }

    /// <summary>One pass over the common number shapes (<c>-12</c>, <c>3.25</c>, <c>.5</c>); false for anything else.</summary>
    private bool TryFastNumber(ReadOnlySpan<byte> data, int start)
    {
        var i = start;
        var negative = data[i] == '-';
        if (negative)
        {
            i++;
        }

        long integer = 0;
        var digits = 0;
        while ((uint)i < (uint)data.Length && Chars.IsDigit(data[i]) && digits < 15)
        {
            integer = (integer * 10) + (data[i] - '0');
            digits++;
            i++;
        }

        var isReal = false;
        long fraction = 0;
        var scale = 0;
        if ((uint)i < (uint)data.Length && data[i] == '.')
        {
            isReal = true;
            i++;
            while ((uint)i < (uint)data.Length && Chars.IsDigit(data[i]) && scale < 15)
            {
                fraction = (fraction * 10) + (data[i] - '0');
                scale++;
                i++;
            }
        }

        if (digits + scale == 0 || ((uint)i < (uint)data.Length && Chars.IsRegular(data[i])))
        {
            return false;
        }

        TokenStart = start;
        TokenLength = i - start;
        Position = i;
        if (isReal)
        {
            var value = integer + (fraction / Pow10[scale]);
            RealValue = negative ? -value : value;
            Kind = TokenKind.Real;
        }
        else
        {
            IntValue = negative ? -integer : integer;
            Kind = TokenKind.Integer;
        }

        return true;
    }

    private void SetToken(int start, int length, int next)
    {
        TokenStart = start;
        TokenLength = length;
        Position = next;
    }

    private TokenKind ParseNumber(ReadOnlySpan<byte> s)
    {
        var i = 0;
        var negative = false;
        while (i < s.Length && s[i] is (byte)'-' or (byte)'+')
        {
            negative |= s[i] == '-';
            i++;
        }

        long integer = 0;
        var digits = 0;
        var overflow = false;
        var intStart = i;
        while (i < s.Length && Chars.IsDigit(s[i]))
        {
            if (digits < 18)
            {
                integer = (integer * 10) + (s[i] - '0');
            }
            else
            {
                overflow = true;
            }

            digits++;
            i++;
        }

        if (i == s.Length && !overflow)
        {
            IntValue = negative ? -integer : integer;
            return digits > 0 ? TokenKind.Integer : TokenKind.Keyword;
        }

        if (overflow)
        {
            var whole = 0.0;
            for (var k = intStart; k < i; k++)
            {
                whole = (whole * 10) + (s[k] - '0');
            }

            RealValue = negative ? -whole : whole;
        }
        else
        {
            RealValue = integer;
        }

        if (i < s.Length && s[i] == '.')
        {
            i++;
            long fraction = 0;
            var scale = 0;
            while (i < s.Length && Chars.IsDigit(s[i]))
            {
                if (scale < 18)
                {
                    fraction = (fraction * 10) + (s[i] - '0');
                    scale++;
                }

                digits++;
                i++;
            }

            var value = (overflow ? Math.Abs(RealValue) : integer) + (fraction / Pow10[scale]);
            RealValue = negative ? -value : value;
        }
        else if (!overflow)
        {
            RealValue = negative ? -integer : integer;
        }

        if (digits == 0)
        {
            return TokenKind.Keyword;
        }

        if (i < s.Length && !overflow && s.IndexOf((byte)'.') < 0)
        {
            IntValue = negative ? -integer : integer;
            return TokenKind.Integer;
        }

        return TokenKind.Real;
    }
}
