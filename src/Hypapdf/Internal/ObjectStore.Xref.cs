namespace Hypapdf.Internal;

internal sealed partial class ObjectStore
{
    private bool LoadXref()
    {
        var data = _data.Span;
        var tail = Math.Max(0, data.Length - 4096);
        var at = data[tail..].LastIndexOf("startxref"u8);
        if (at < 0)
        {
            return false;
        }

        var lexer = new Lexer(data, tail + at + 9);
        var start = lexer.ReadUnsigned();
        if (start < 0)
        {
            return false;
        }

        _busyThread = Environment.CurrentManagedThreadId;
        try
        {
            return LoadXrefChain(start);
        }
        finally
        {
            _busyThread = -1;
        }
    }

    private bool LoadXrefChain(long start)
    {
        var builder = new XrefBuilder(Options.MaxObjects);
        var visited = new HashSet<long>();
        var offset = start;
        PdfDictionary? newest = null;
        var trailers = new List<PdfDictionary>();
        while (offset >= 0 && visited.Add(offset))
        {
            var trailer = ReadSection(offset, builder) ?? (HeaderOffset > 0 ? ReadSection(offset + HeaderOffset, builder) : null);
            if (trailer is null)
            {
                if (newest is null)
                {
                    return false;
                }

                break;
            }

            newest ??= trailer;
            trailers.Add(trailer);
            offset = trailer.Get(PdfName.Prev) is PdfInteger prev ? prev.Value : -1;
        }

        if (newest is null)
        {
            return false;
        }

        _table = new Table(builder.ToArray());
        Trailer = MergeTrailers(trailers);
        return true;
    }

    private PdfDictionary MergeTrailers(List<PdfDictionary> trailers)
    {
        if (trailers.Count == 1)
        {
            return trailers[0];
        }

        var keys = new List<PdfName>();
        var values = new List<PdfObject>();
        foreach (var trailer in trailers)
        {
            foreach (var (key, value) in trailer)
            {
                if (!keys.Contains(key))
                {
                    keys.Add(key);
                    values.Add(value);
                }
            }
        }

        return new PdfDictionary(keys.ToArray(), values.ToArray(), this);
    }

    /// <summary>Reads the cross-reference section at <paramref name="offset"/> into <paramref name="builder"/>; returns its trailer.</summary>
    private PdfDictionary? ReadSection(long offset, XrefBuilder builder)
    {
        var data = _data.Span;
        if (offset < 0 || offset >= data.Length)
        {
            return null;
        }

        var lexer = new Lexer(data, (int)offset);
        lexer.SkipWhitespace();
        if (data[lexer.Position..].StartsWith("xref"u8))
        {
            lexer.Position += 4;
            return ReadTable(ref lexer, builder);
        }

        return ReadXrefStream(offset, builder);
    }

    private PdfDictionary? ReadTable(ref Lexer lexer, XrefBuilder builder)
    {
        var data = _data.Span;
        var pending = new List<(int Number, XrefEntry Entry)>();
        while (true)
        {
            lexer.SkipWhitespace();
            if (lexer.Position >= data.Length || data[lexer.Position..].StartsWith("trailer"u8))
            {
                break;
            }

            var first = lexer.ReadUnsigned();
            var count = lexer.ReadUnsigned();
            if (first < 0 || count < 0 || first + count > Options.MaxObjects)
            {
                break;
            }

            for (var i = 0; i < count; i++)
            {
                var entryOffset = lexer.ReadUnsigned();
                var generation = lexer.ReadUnsigned();
                lexer.SkipWhitespace();
                if (entryOffset < 0 || generation < 0 || lexer.Position >= data.Length)
                {
                    return null;
                }

                var type = data[lexer.Position++];
                if (type is not ((byte)'n' or (byte)'f'))
                {
                    return null;
                }

                if (i == 0 && first == 1 && type == 'f' && entryOffset == 0 && generation == 65535)
                {
                    first = 0;
                }

                pending.Add(((int)(first + i), new XrefEntry
                {
                    Offset = entryOffset,
                    Generation = (int)Math.Min(generation, int.MaxValue),
                    Type = type == 'n' ? XrefType.InFile : XrefType.Free,
                }));
            }
        }

        if (!data[lexer.Position..].StartsWith("trailer"u8))
        {
            return null;
        }

        var reader = new ObjectReader(data, lexer.Position + 7, Names, this);
        if (reader.ReadObject() is not PdfDictionary trailer)
        {
            return null;
        }

        if (trailer.Get(PdfName.XRefStm) is PdfInteger hybrid)
        {
            ReadXrefStream(hybrid.Value, builder);
        }

        foreach (var (number, entry) in pending)
        {
            if (number == 0 && entry.Type == XrefType.InFile)
            {
                continue;
            }

            builder.Set(number, entry);
        }

        return trailer;
    }

    private PdfDictionary? ReadXrefStream(long offset, XrefBuilder builder)
    {
        if (ReadIndirect(offset, -1) is not PdfStream stream)
        {
            return null;
        }

        var dict = stream.Dictionary;
        var w = dict.GetArray(PdfName.W);
        if (w is null || w.Count < 3)
        {
            return null;
        }

        var w0 = (int)w.GetNumber(0);
        var w1 = (int)w.GetNumber(1);
        var w2 = (int)w.GetNumber(2);
        if (w0 is < 0 or > 4 || w1 is < 0 or > 8 || w2 is < 0 or > 8 || w0 + w1 + w2 == 0)
        {
            return null;
        }

        var size = dict.GetInteger(PdfName.Size, 0);
        var index = dict.GetArray(PdfName.Index);
        var ranges = new List<(long First, long Count)>();
        if (index is not null && index.Count >= 2)
        {
            for (var i = 0; i + 1 < index.Count; i += 2)
            {
                ranges.Add(((long)index.GetNumber(i), (long)index.GetNumber(i + 1)));
            }
        }
        else
        {
            ranges.Add((0, size));
        }

        var bytes = stream.GetData();
        var rowSize = w0 + w1 + w2;
        var pos = 0;
        foreach (var (first, count) in ranges)
        {
            if (first < 0 || count < 0 || first + count > Options.MaxObjects)
            {
                return null;
            }

            for (var i = 0; i < count && pos + rowSize <= bytes.Length; i++, pos += rowSize)
            {
                var type = w0 == 0 ? 1 : ReadField(bytes, pos, w0);
                var f2 = ReadField(bytes, pos + w0, w1);
                var f3 = ReadField(bytes, pos + w0 + w1, w2);
                var entry = type switch
                {
                    0 => new XrefEntry { Type = XrefType.Free },
                    1 => new XrefEntry { Type = XrefType.InFile, Offset = f2, Generation = (int)Math.Min(f3, int.MaxValue) },
                    2 => new XrefEntry { Type = XrefType.InStream, StreamNumber = (int)Math.Min(f2, int.MaxValue), Offset = f3 },
                    _ => default,
                };
                if (entry.Type != XrefType.Unset && !(first + i == 0 && entry.Type != XrefType.Free))
                {
                    builder.Set((int)(first + i), entry);
                }
            }
        }

        return dict;
    }

    private static long ReadField(byte[] bytes, int pos, int width)
    {
        long value = 0;
        for (var i = 0; i < width; i++)
        {
            value = (value << 8) | bytes[pos + i];
        }

        return value;
    }

    /// <summary>Rebuilds the cross-reference table by scanning the file for <c>n g obj</c> headers and trailers.</summary>
    private void Repair()
    {
        lock (_repairLock)
        {
            if (_repaired || _busyThread == Environment.CurrentManagedThreadId)
            {
                return;
            }

            _busyThread = Environment.CurrentManagedThreadId;
            try
            {
                RepairLocked();
            }
            finally
            {
                _busyThread = -1;
            }
        }
    }

    private void RepairLocked()
    {
        var data = _data.Span;
        var builder = new XrefBuilder(Options.MaxObjects);
        var found = new Dictionary<int, long>();
        var pos = 0;
        while (pos < data.Length)
        {
            var at = data[pos..].IndexOf("obj"u8);
            if (at < 0)
            {
                break;
            }

            at += pos;
            pos = at + 3;
            if (at == 0 || !Chars.IsWhitespace(data[at - 1]) || (pos < data.Length && Chars.IsRegular(data[pos])))
            {
                continue;
            }

            var start = ParseObjectHeaderBackwards(data, at, out var number);
            if (start >= 0 && number < Options.MaxObjects)
            {
                found[number] = start;
                pos = SkipStreamBody(data, pos);
            }
        }

        foreach (var (number, offset) in found)
        {
            builder.Set(number, new XrefEntry { Type = XrefType.InFile, Offset = offset });
        }

        _table = new Table(builder.ToArray());
        AddObjectStreamEntries(builder, found);
        _table = new Table(builder.ToArray());

        var trailer = FindTrailer(data);
        if (trailer is not null)
        {
            Trailer = trailer;
        }

        _repaired = true;
    }

    /// <summary>
    /// After an object header, moves past the object's stream data (if it has one before its <c>endobj</c>), so that
    /// bytes inside streams are not taken for object headers. Searches are bounded to keep the scan linear.
    /// </summary>
    private static int SkipStreamBody(ReadOnlySpan<byte> data, int pos)
    {
        const int Window = 64 * 1024;
        var window = data[pos..Math.Min(data.Length, pos + Window)];
        var stream = window.IndexOf("stream"u8);
        if (stream < 0)
        {
            return pos;
        }

        var endobj = window[..stream].IndexOf("endobj"u8);
        if (endobj >= 0)
        {
            return pos;
        }

        var bodyStart = pos + stream + 6;
        var end = data[bodyStart..].IndexOf("endstream"u8);
        if (end >= 0)
        {
            return bodyStart + end + 9;
        }

        end = data[bodyStart..].IndexOf("endobj"u8);
        return end < 0 ? data.Length : bodyStart + end + 6;
    }

    private void AddObjectStreamEntries(XrefBuilder builder, Dictionary<int, long> found)
    {
        var data = _data.Span;
        foreach (var (number, offset) in found)
        {
            var window = data.Slice((int)offset, (int)Math.Min(512, data.Length - offset));
            if (window.IndexOf("/ObjStm"u8) < 0)
            {
                continue;
            }

            if (ReadIndirect(offset, number) is not PdfStream stream || !stream.Dictionary.IsType(PdfName.Type, PdfName.ObjStm))
            {
                continue;
            }

            ObjectStream? os;
            try
            {
                os = ObjectStream.Parse(stream);
            }
            catch (PdfFormatException)
            {
                continue;
            }

            if (os is null)
            {
                continue;
            }

            for (var i = 0; i < os.Numbers.Length; i++)
            {
                if (!found.ContainsKey(os.Numbers[i]) && os.Numbers[i] < Options.MaxObjects)
                {
                    builder.Set(os.Numbers[i], new XrefEntry { Type = XrefType.InStream, StreamNumber = number, Offset = i });
                }
            }
        }
    }

    private PdfDictionary? FindTrailer(ReadOnlySpan<byte> data)
    {
        PdfDictionary? best = null;
        var pos = data.Length;
        while (pos > 0)
        {
            var at = data[..pos].LastIndexOf("trailer"u8);
            if (at < 0)
            {
                break;
            }

            pos = at;
            var reader = new ObjectReader(data, at + 7, Names, this);
            if (reader.ReadObject() is PdfDictionary dict && dict.GetDictionary(PdfName.Root) is not null)
            {
                best = dict;
                break;
            }
        }

        var entries = _table.Entries;
        if (best is null)
        {
            for (var i = entries.Length - 1; i > 0 && best is null; i--)
            {
                if (entries[i].Type == XrefType.InFile && IsXrefStreamAt(data, entries[i].Offset) &&
                    GetObject(i) is PdfStream { Dictionary: var d } && d.IsType(PdfName.Type, PdfName.XRef) &&
                    d.GetDictionary(PdfName.Root) is not null)
                {
                    best = d;
                }
            }
        }

        if (best is not null)
        {
            return best;
        }

        for (var i = 1; i < entries.Length; i++)
        {
            if (entries[i].Type == XrefType.InFile && !MentionsCatalog(data, entries[i].Offset))
            {
                continue;
            }

            if (entries[i].Type != XrefType.Unset && GetObject(i) is PdfDictionary d && d.IsType(PdfName.Type, PdfName.Catalog))
            {
                return new PdfDictionary([PdfName.Root], [new PdfReference(i, 0)], this);
            }
        }

        return null;
    }

    private static bool MentionsCatalog(ReadOnlySpan<byte> data, long offset)
    {
        var window = data.Slice((int)offset, (int)Math.Min(4096, data.Length - offset));
        return window.IndexOf("/Catalog"u8) >= 0;
    }

    private static bool IsXrefStreamAt(ReadOnlySpan<byte> data, long offset)
    {
        var window = data.Slice((int)offset, (int)Math.Min(1024, data.Length - offset));
        return window.IndexOf("/XRef"u8) >= 0;
    }

    private static long ParseObjectHeaderBackwards(ReadOnlySpan<byte> data, int objAt, out int number)
    {
        number = -1;
        var i = objAt - 1;
        while (i >= 0 && Chars.IsWhitespace(data[i]))
        {
            i--;
        }

        var genEnd = i;
        while (i >= 0 && Chars.IsDigit(data[i]))
        {
            i--;
        }

        if (i == genEnd || genEnd - i > 5 || i < 0 || !Chars.IsWhitespace(data[i]))
        {
            return -1;
        }

        while (i >= 0 && Chars.IsWhitespace(data[i]))
        {
            i--;
        }

        var numEnd = i;
        while (i >= 0 && Chars.IsDigit(data[i]))
        {
            i--;
        }

        if (i == numEnd || numEnd - i > 10 || (i >= 0 && Chars.IsRegular(data[i])))
        {
            return -1;
        }

        long value = 0;
        for (var k = i + 1; k <= numEnd; k++)
        {
            value = (value * 10) + (data[k] - '0');
        }

        if (value <= 0 || value > int.MaxValue)
        {
            return -1;
        }

        number = (int)value;
        return i + 1;
    }

    private sealed class XrefBuilder(int maxObjects)
    {
        private XrefEntry[] _entries = new XrefEntry[64];
        private int _count;

        public void Set(int number, XrefEntry entry)
        {
            if (number < 0 || number >= maxObjects)
            {
                return;
            }

            if (number >= _entries.Length)
            {
                Array.Resize(ref _entries, Math.Min(maxObjects, Math.Max(number + 1, _entries.Length * 2)));
            }

            if (_entries[number].Type == XrefType.Unset)
            {
                _entries[number] = entry;
            }

            _count = Math.Max(_count, number + 1);
        }

        public XrefEntry[] ToArray() => _entries.AsSpan(0, _count).ToArray();
    }
}
