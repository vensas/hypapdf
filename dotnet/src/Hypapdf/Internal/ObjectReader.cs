namespace Hypapdf.Internal;

/// <summary>Parses PDF objects from a byte span. Strings are decrypted when an object number is given.</summary>
internal ref struct ObjectReader
{
    private const int MaxDepth = 256;

    [ThreadStatic]
    private static Pool? t_pool;

    private readonly NameTable _names;
    private readonly ObjectStore? _store;
    private readonly int _objectNumber;
    private readonly int _generation;
    private readonly bool _decrypt;
    private Lexer _lexer;

    public ObjectReader(ReadOnlySpan<byte> data, int position, NameTable names, ObjectStore? store, int objectNumber = 0, int generation = 0, bool decrypt = false)
    {
        _lexer = new Lexer(data, position);
        _names = names;
        _store = store;
        _objectNumber = objectNumber;
        _generation = generation;
        _decrypt = decrypt && store?.Security is not null;
    }

    public int Position
    {
        readonly get => _lexer.Position;
        set => _lexer.Position = value;
    }

    public readonly TokenKind Kind => _lexer.Kind;

    public readonly ReadOnlySpan<byte> Token => _lexer.Token;

    public readonly long IntValue => _lexer.IntValue;

    public readonly int TokenStart => _lexer.TokenStart;

    public readonly ReadOnlySpan<byte> Data => _lexer.Data;

    public readonly bool IsKeyword(ReadOnlySpan<byte> keyword) => _lexer.IsKeyword(keyword);

    public TokenKind NextToken() => _lexer.Next();

    public void SkipWhitespace() => _lexer.SkipWhitespace();

    public long ReadUnsigned() => _lexer.ReadUnsigned();

    /// <summary>Reads the next object; null at the end of input or when the next token is not the start of an object.</summary>
    public PdfObject? ReadObject()
    {
        _lexer.Next();
        return ParseCurrent(0);
    }

    public PdfName InternName(ReadOnlySpan<byte> raw) => _names.InternEscaped(raw);

    private PdfObject? ParseCurrent(int depth)
    {
        switch (_lexer.Kind)
        {
            case TokenKind.Integer:
                return (PdfObject?)TryReference(_lexer.IntValue) ?? PdfInteger.Get(_lexer.IntValue);
            case TokenKind.Real:
                return new PdfReal(_lexer.RealValue);
            case TokenKind.Name:
                return InternName(_lexer.Token);
            case TokenKind.String:
                return MakeString(Lexer.DecodeLiteral(_lexer.Token), false);
            case TokenKind.HexString:
                return MakeString(Lexer.DecodeHex(_lexer.Token), true);
            case TokenKind.ArrayStart:
                return ParseArray(depth + 1);
            case TokenKind.DictStart:
                return ParseDictionary(depth + 1);
            case TokenKind.Keyword:
                var token = _lexer.Token;
                if (token.SequenceEqual("true"u8))
                {
                    return PdfBoolean.True;
                }

                if (token.SequenceEqual("false"u8))
                {
                    return PdfBoolean.False;
                }

                if (token.SequenceEqual("null"u8))
                {
                    return PdfNull.Instance;
                }

                return null;
            default:
                return null;
        }
    }

    private PdfString MakeString(byte[] bytes, bool hex)
    {
        if (_decrypt && bytes.Length > 0)
        {
            bytes = _store!.Security!.DecryptString(bytes, _objectNumber, _generation);
        }

        return new PdfString(bytes, hex);
    }

    private PdfReference? TryReference(long number)
    {
        var data = _lexer.Data;
        var pos = _lexer.Position;
        while (pos < data.Length && Chars.IsWhitespace(data[pos]))
        {
            pos++;
        }

        var genStart = pos;
        long generation = 0;
        while (pos < data.Length && Chars.IsDigit(data[pos]) && pos - genStart < 10)
        {
            generation = (generation * 10) + (data[pos] - '0');
            pos++;
        }

        if (pos == genStart || (pos < data.Length && Chars.IsRegular(data[pos])))
        {
            return null;
        }

        while (pos < data.Length && Chars.IsWhitespace(data[pos]))
        {
            pos++;
        }

        if (pos >= data.Length || data[pos] != 'R' || (pos + 1 < data.Length && Chars.IsRegular(data[pos + 1])))
        {
            return null;
        }

        if (number is < 0 or > int.MaxValue || generation > 65535)
        {
            _lexer.Position = pos + 1;
            return null;
        }

        _lexer.Position = pos + 1;
        return new PdfReference((int)number, (int)generation);
    }

    private PdfArray ParseArray(int depth)
    {
        if (depth > MaxDepth)
        {
            throw new PdfFormatException("Objects are nested too deeply.");
        }

        var pool = t_pool ??= new Pool();
        var items = pool.RentObjects();
        try
        {
            while (true)
            {
                var kind = _lexer.Next();
                if (kind is TokenKind.ArrayEnd or TokenKind.End)
                {
                    break;
                }

                if (kind == TokenKind.DictEnd)
                {
                    _lexer.Position = _lexer.TokenStart;
                    break;
                }

                var item = ParseCurrent(depth);
                if (item is null)
                {
                    if (kind == TokenKind.Keyword && IsObjectEnd(_lexer.Token))
                    {
                        _lexer.Position = _lexer.TokenStart;
                        break;
                    }

                    continue;
                }

                items.Add(item);
            }

            return new PdfArray(items.Count == 0 ? [] : items.ToArray(), _store);
        }
        finally
        {
            pool.Return(items);
        }
    }

    private PdfDictionary ParseDictionary(int depth)
    {
        if (depth > MaxDepth)
        {
            throw new PdfFormatException("Objects are nested too deeply.");
        }

        var pool = t_pool ??= new Pool();
        var keys = pool.RentNames();
        var values = pool.RentObjects();
        try
        {
            while (true)
            {
                var kind = _lexer.Next();
                if (kind is TokenKind.DictEnd or TokenKind.End)
                {
                    break;
                }

                if (kind != TokenKind.Name)
                {
                    if (kind == TokenKind.Keyword && IsObjectEnd(_lexer.Token))
                    {
                        _lexer.Position = _lexer.TokenStart;
                        break;
                    }

                    if (kind is TokenKind.ArrayStart or TokenKind.DictStart)
                    {
                        ParseCurrent(depth);
                    }

                    continue;
                }

                var key = InternName(_lexer.Token);
                var valueKind = _lexer.Next();
                if (valueKind == TokenKind.DictEnd || valueKind == TokenKind.End)
                {
                    break;
                }

                var value = ParseCurrent(depth);
                if (value is null)
                {
                    if (valueKind == TokenKind.Keyword && IsObjectEnd(_lexer.Token))
                    {
                        _lexer.Position = _lexer.TokenStart;
                        break;
                    }

                    continue;
                }

                if (value is PdfNull)
                {
                    continue;
                }

                keys.Add(key);
                values.Add(value);
            }

            return keys.Count == 0 ? new PdfDictionary([], [], _store) : new PdfDictionary(keys.ToArray(), values.ToArray(), _store);
        }
        finally
        {
            pool.Return(keys);
            pool.Return(values);
        }
    }

    private static bool IsObjectEnd(ReadOnlySpan<byte> keyword) =>
        keyword.SequenceEqual("endobj"u8) || keyword.SequenceEqual("stream"u8) || keyword.SequenceEqual("obj"u8) ||
        keyword.SequenceEqual("endstream"u8) || keyword.SequenceEqual("xref"u8) || keyword.SequenceEqual("trailer"u8);

    private sealed class Pool
    {
        private readonly Stack<List<PdfObject>> _objects = new();
        private readonly Stack<List<PdfName>> _names = new();

        public List<PdfObject> RentObjects() => _objects.Count > 0 ? _objects.Pop() : new List<PdfObject>(16);

        public List<PdfName> RentNames() => _names.Count > 0 ? _names.Pop() : new List<PdfName>(16);

        public void Return(List<PdfObject> list)
        {
            if (list.Capacity <= 4096)
            {
                list.Clear();
                _objects.Push(list);
            }
        }

        public void Return(List<PdfName> list)
        {
            if (list.Capacity <= 4096)
            {
                list.Clear();
                _names.Push(list);
            }
        }
    }
}
