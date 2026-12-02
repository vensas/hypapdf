using Hypapdf.Security;

namespace Hypapdf.Internal;

internal enum XrefType : byte
{
    Unset,
    Free,
    InFile,
    InStream,
}

/// <summary>One cross-reference entry in eight bytes: the type, the offset (or index in an object stream) and the object stream number.</summary>
internal readonly struct XrefEntry
{
    private const long Max = int.MaxValue;

    private readonly ulong _bits;

    private XrefEntry(XrefType type, long offset, long streamNumber) =>
        _bits = ((ulong)type << 62) | ((ulong)Math.Clamp(offset, 0, Max) << 31) | (ulong)Math.Clamp(streamNumber, 0, Max);

    public static XrefEntry Free => new(XrefType.Free, 0, 0);

    public XrefType Type => (XrefType)(_bits >> 62);

    /// <summary>The byte offset of an object in the file, or its index in an object stream.</summary>
    public int Offset => (int)((_bits >> 31) & Max);

    public int StreamNumber => (int)(_bits & Max);

    public static XrefEntry InFile(long offset) => new(XrefType.InFile, offset, 0);

    public static XrefEntry InStream(long streamNumber, long index) => new(XrefType.InStream, index, streamNumber);
}

/// <summary>
/// Resolves indirect objects of one document. Objects are parsed on first use and cached; the cache and the
/// object-stream cache are safe for concurrent readers. A damaged cross-reference table is rebuilt once by scanning
/// the file.
/// </summary>
internal sealed partial class ObjectStore
{
    private const int MaxResolveDepth = 64;

    [ThreadStatic]
    private static int t_depth;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly object _repairLock = new();
    private readonly object _streamLock = new();
    private readonly Dictionary<int, ObjectStream?> _objectStreams = [];
    private volatile Table _table;
    private volatile bool _repaired;
    private volatile int _busyThread = -1;
    private int _encryptObjectNumber = -1;

    public ObjectStore(ReadOnlyMemory<byte> data, PdfReadOptions options)
    {
        _data = data;
        Options = options;
        _table = new Table([], 0);
        HeaderOffset = Math.Max(0, data.Span[..Math.Min(data.Length, 1024)].IndexOf("%PDF-"u8));
    }

    public NameTable Names { get; } = new();

    public PdfReadOptions Options { get; }

    public SecurityHandler? Security { get; private set; }

    public PdfDictionary Trailer { get; private set; } = PdfDictionary.Empty;

    public int HeaderOffset { get; }

    public bool WasRepaired => _repaired;

    public int Count => _table.Count;

    public ReadOnlySpan<byte> Span => _data.Span;

    public ReadOnlyMemory<byte> Memory => _data;

    public void Load()
    {
        var loaded = false;
        try
        {
            loaded = LoadXref();
        }
        catch (PdfException)
        {
        }
        catch (ArgumentException)
        {
        }
        catch (IndexOutOfRangeException)
        {
        }

        if (!loaded || Trailer.GetDictionary(PdfName.Root) is null)
        {
            Repair();
        }

        if (Trailer.GetDictionary(PdfName.Root) is null)
        {
            throw new PdfFormatException("The document has no catalog (no /Root in the trailer and none found in the file).");
        }
    }

    public void SetUpSecurity(string? password)
    {
        var raw = Trailer.GetRaw(PdfName.Encrypt);
        if (raw is null or PdfNull)
        {
            return;
        }

        if (raw is PdfReference r)
        {
            _encryptObjectNumber = r.ObjectNumber;
        }

        if (Resolve(raw) is not PdfDictionary encrypt)
        {
            return;
        }

        var id = (Trailer.Get(PdfName.ID) as PdfArray)?.Get(0) as PdfString;
        Security = SecurityHandler.Create(encrypt, id?.Bytes ?? [], password);
        Array.Clear(_table.Cache);
        lock (_streamLock)
        {
            _objectStreams.Clear();
        }
    }

    public PdfObject Resolve(PdfObject obj)
    {
        var hops = 0;
        while (obj is PdfReference r)
        {
            if (++hops > 32)
            {
                return PdfNull.Instance;
            }

            obj = GetObject(r.ObjectNumber) ?? PdfNull.Instance;
        }

        return obj;
    }

    /// <summary>
    /// Resolves a reference without adding the object to the cache, for objects that are read once and then dropped
    /// (annotations during text extraction), so that they do not stay in memory with the document. A cached object is
    /// returned from the cache; an object that cannot be read directly goes through <see cref="Resolve"/> (and repair).
    /// </summary>
    public PdfObject ResolveTransient(PdfObject obj)
    {
        if (obj is not PdfReference r)
        {
            return obj;
        }

        var table = _table;
        var number = r.ObjectNumber;
        if ((uint)number < (uint)table.Cache.Length && Volatile.Read(ref table.Cache[number]) is { } cached)
        {
            return Resolve(cached);
        }

        if (t_depth >= MaxResolveDepth)
        {
            return PdfNull.Instance;
        }

        t_depth++;
        try
        {
            return Load(table, number) is { } loaded ? Resolve(loaded) : Resolve(r);
        }
        finally
        {
            t_depth--;
        }
    }

    internal bool IsCached(int number)
    {
        var table = _table;
        return (uint)number < (uint)table.Cache.Length && Volatile.Read(ref table.Cache[number]) is not null;
    }

    public PdfObject? GetObject(int number)
    {
        var table = _table;
        if ((uint)number < (uint)table.Cache.Length)
        {
            var cached = Volatile.Read(ref table.Cache[number]);
            if (cached is not null)
            {
                return cached;
            }
        }

        if (t_depth >= MaxResolveDepth)
        {
            return null;
        }

        t_depth++;
        try
        {
            var obj = Load(table, number);
            if (obj is null && !_repaired && _busyThread != Environment.CurrentManagedThreadId && NeedsRepair(table, number))
            {
                Repair();
                table = _table;
                obj = Load(table, number);
            }

            if (obj is null || (uint)number >= (uint)table.Cache.Length)
            {
                return obj;
            }

            return Interlocked.CompareExchange(ref table.Cache[number], obj, null) ?? obj;
        }
        finally
        {
            t_depth--;
        }
    }

    private static bool NeedsRepair(Table table, int number)
    {
        if ((uint)number >= (uint)table.Count)
        {
            return true;
        }

        return table.Entries[number].Type is XrefType.InFile or XrefType.InStream or XrefType.Unset;
    }

    private PdfObject? Load(Table table, int number)
    {
        if ((uint)number >= (uint)table.Count)
        {
            return null;
        }

        var entry = table.Entries[number];
        try
        {
            switch (entry.Type)
            {
                case XrefType.InFile:
                    return ReadIndirect(entry.Offset, number) ??
                        (HeaderOffset > 0 ? ReadIndirect((long)entry.Offset + HeaderOffset, number) : null);
                case XrefType.InStream:
                    return ReadFromObjectStream(entry.StreamNumber, entry.Offset, number);
                default:
                    return null;
            }
        }
        catch (PdfFormatException)
        {
            return null;
        }
    }

    /// <summary>Parses the indirect object at <paramref name="offset"/>; null if it is not object <paramref name="expected"/> (or any, when -1).</summary>
    internal PdfObject? ReadIndirect(long offset, int expected) => ReadIndirect(offset, expected, out _);

    internal PdfObject? ReadIndirect(long offset, int expected, out int number)
    {
        number = -1;
        var data = _data.Span;
        if (offset < 0 || offset >= data.Length)
        {
            return null;
        }

        var decrypt = Security is not null;
        var reader = new ObjectReader(data, (int)offset, Names, this);
        var num = reader.ReadUnsigned();
        var gen = reader.ReadUnsigned();
        if (num < 0 || gen < 0 || num > int.MaxValue || (expected >= 0 && num != expected))
        {
            return null;
        }

        reader.SkipWhitespace();
        var pos = reader.Position;
        if (pos + 3 > data.Length || !data.Slice(pos, 3).SequenceEqual("obj"u8))
        {
            return null;
        }

        number = (int)num;
        reader = new ObjectReader(data, pos + 3, Names, this, number, (int)gen, decrypt && number != _encryptObjectNumber);
        var obj = reader.ReadObject() ?? PdfNull.Instance;
        if (obj is not PdfDictionary dict)
        {
            return obj;
        }

        if (reader.NextToken() != TokenKind.Keyword || !reader.IsKeyword("stream"u8))
        {
            return dict;
        }

        var start = reader.Position;
        while (start < data.Length && data[start] == ' ')
        {
            start++;
        }

        if (start < data.Length && data[start] == '\r')
        {
            start++;
        }

        if (start < data.Length && data[start] == '\n')
        {
            start++;
        }

        var length = StreamLength(dict, data, start);
        return new PdfStream(dict, _data.Slice(start, length), number, (int)gen, this);
    }

    private int StreamLength(PdfDictionary dict, ReadOnlySpan<byte> data, int start)
    {
        var declared = Resolve(dict.GetRaw(PdfName.Length) ?? PdfNull.Instance) is PdfInteger i ? i.Value : -1;
        if (declared >= 0 && start + declared <= data.Length && EndstreamFollows(data, (int)(start + declared)))
        {
            return (int)declared;
        }

        var found = data[start..].IndexOf("endstream"u8);
        if (found < 0)
        {
            return declared >= 0 && start + declared <= data.Length ? (int)declared : data.Length - start;
        }

        var end = start + found;
        if (end > start && data[end - 1] == '\n')
        {
            end--;
        }

        if (end > start && data[end - 1] == '\r')
        {
            end--;
        }

        return end - start;
    }

    private static bool EndstreamFollows(ReadOnlySpan<byte> data, int pos)
    {
        while (pos < data.Length && Chars.IsWhitespace(data[pos]))
        {
            pos++;
        }

        return data[pos..].StartsWith("endstream"u8) || data[pos..].StartsWith("endobj"u8);
    }

    private PdfObject? ReadFromObjectStream(int streamNumber, int index, int number)
    {
        var os = GetObjectStream(streamNumber);
        if (os is null)
        {
            return null;
        }

        var offset = -1;
        if ((uint)index < (uint)os.Numbers.Length && os.Numbers[index] == number)
        {
            offset = os.Offsets[index];
        }
        else if (os.IndexOf(number) is var at && at >= 0)
        {
            offset = os.Offsets[at];
        }

        if (offset < 0 || os.First + offset >= os.Data.Length)
        {
            return null;
        }

        var end = Math.Clamp(os.First + os.EndOf(offset), os.First + offset, os.Data.Length);
        var reader = new ObjectReader(os.Data.AsSpan(0, end), os.First + offset, Names, this);
        return reader.ReadObject();
    }

    private ObjectStream? GetObjectStream(int number)
    {
        lock (_streamLock)
        {
            if (_objectStreams.TryGetValue(number, out var cached))
            {
                return cached;
            }
        }

        ObjectStream? os = null;
        if (GetObject(number) is PdfStream stream)
        {
            try
            {
                os = ObjectStream.Parse(stream);
            }
            catch (PdfFormatException)
            {
            }
        }

        lock (_streamLock)
        {
            _objectStreams[number] = os;
        }

        return os;
    }

    private sealed class Table(XrefEntry[] entries, int count)
    {
        public XrefEntry[] Entries { get; } = entries;

        public int Count { get; } = count;

        public PdfObject?[] Cache { get; } = new PdfObject?[count];
    }

    internal sealed class ObjectStream
    {
        private ObjectStream(byte[] data, int first, int[] numbers, int[] offsets)
        {
            Data = data;
            First = first;
            Numbers = numbers;
            Offsets = offsets;
        }

        public byte[] Data { get; }

        public int First { get; }

        public int[] Numbers { get; }

        public int[] Offsets { get; }

        private Dictionary<int, int>? _index;
        private int[]? _sortedOffsets;

        /// <summary>Where the object at <paramref name="offset"/> ends: the next object's offset, or the end of the data.</summary>
        public int EndOf(int offset)
        {
            var sorted = Volatile.Read(ref _sortedOffsets);
            if (sorted is null)
            {
                sorted = (int[])Offsets.Clone();
                Array.Sort(sorted);
                Volatile.Write(ref _sortedOffsets, sorted);
            }

            var at = Array.BinarySearch(sorted, offset + 1);
            at = at < 0 ? ~at : at;
            return at < sorted.Length ? sorted[at] : Data.Length - First;
        }

        /// <summary>The position of an object in this stream when the cross-reference index is wrong; -1 if absent.</summary>
        public int IndexOf(int number)
        {
            var index = Volatile.Read(ref _index);
            if (index is null)
            {
                index = new Dictionary<int, int>(Numbers.Length);
                for (var i = 0; i < Numbers.Length; i++)
                {
                    index.TryAdd(Numbers[i], i);
                }

                Volatile.Write(ref _index, index);
            }

            return index.TryGetValue(number, out var at) ? at : -1;
        }

        public static ObjectStream? Parse(PdfStream stream)
        {
            var n = stream.Dictionary.GetInteger(PdfName.N, -1);
            var first = stream.Dictionary.GetInteger(PdfName.First, -1);
            var data = stream.GetData();
            if (n < 0 || first < 0 || first > data.Length || n > data.Length)
            {
                return null;
            }

            var numbers = new int[n];
            var offsets = new int[n];
            var lexer = new Lexer(data.AsSpan(0, (int)first));
            for (var i = 0; i < n; i++)
            {
                var num = lexer.ReadUnsigned();
                var off = lexer.ReadUnsigned();
                if (num < 0 || off < 0 || num > int.MaxValue || off > data.Length)
                {
                    Array.Resize(ref numbers, i);
                    Array.Resize(ref offsets, i);
                    break;
                }

                numbers[i] = (int)num;
                offsets[i] = (int)off;
            }

            return new ObjectStream(data, (int)first, numbers, offsets);
        }
    }
}
