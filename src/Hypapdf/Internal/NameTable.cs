using System.Text;

namespace Hypapdf.Internal;

/// <summary>
/// Interns names by their decoded bytes. The shared table of well-known names is read-only; each document has its own
/// table for the rest, so names from one document never keep memory alive after it is disposed.
/// </summary>
internal sealed class NameTable
{
    private static readonly NameTable Known = CreateKnown();
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly object _lock = new();
    private Entry?[] _buckets = new Entry?[256];
    private int _count;

    public PdfName Intern(ReadOnlySpan<byte> name)
    {
        var hash = Hash(name);
        var known = Known.Find(name, hash);
        if (known is not null)
        {
            return known;
        }

        lock (_lock)
        {
            var found = Find(name, hash);
            if (found is not null)
            {
                return found;
            }

            var value = new PdfName(Decode(name));
            Add(name.ToArray(), hash, value);
            return value;
        }
    }

    /// <summary>Interns a name body as written in the file, decoding its <c>#xx</c> escapes.</summary>
    public PdfName InternEscaped(ReadOnlySpan<byte> raw)
    {
        if (raw.IndexOf((byte)'#') < 0)
        {
            return Intern(raw);
        }

        Span<byte> buffer = raw.Length <= 256 ? stackalloc byte[raw.Length] : new byte[raw.Length];
        var n = Lexer.DecodeName(raw, buffer);
        return Intern(buffer[..n]);
    }

    public PdfName Intern(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        return Intern(bytes);
    }

    internal static string Decode(ReadOnlySpan<byte> name)
    {
        foreach (var b in name)
        {
            if (b >= 0x80)
            {
                try
                {
                    return StrictUtf8.GetString(name);
                }
                catch (DecoderFallbackException)
                {
                    return Encoding.Latin1.GetString(name);
                }
            }
        }

        return Encoding.ASCII.GetString(name);
    }

    private static uint Hash(ReadOnlySpan<byte> name)
    {
        var h = 2166136261u;
        foreach (var b in name)
        {
            h = (h ^ b) * 16777619u;
        }

        return h;
    }

    private static NameTable CreateKnown()
    {
        var table = new NameTable();
        foreach (var name in PdfName.KnownNames())
        {
            var bytes = Encoding.ASCII.GetBytes(name.Value);
            table.Add(bytes, Hash(bytes), name);
        }

        return table;
    }

    private PdfName? Find(ReadOnlySpan<byte> name, uint hash)
    {
        var buckets = _buckets;
        for (var e = buckets[hash & (uint)(buckets.Length - 1)]; e is not null; e = e.Next)
        {
            if (e.Hash == hash && name.SequenceEqual(e.Key))
            {
                return e.Value;
            }
        }

        return null;
    }

    private void Add(byte[] key, uint hash, PdfName value)
    {
        if (_count >= _buckets.Length)
        {
            var grown = new Entry?[_buckets.Length * 2];
            foreach (var head in _buckets)
            {
                for (var e = head; e is not null;)
                {
                    var next = e.Next;
                    ref var slot = ref grown[e.Hash & (uint)(grown.Length - 1)];
                    e.Next = slot;
                    slot = e;
                    e = next;
                }
            }

            _buckets = grown;
        }

        ref var bucket = ref _buckets[hash & (uint)(_buckets.Length - 1)];
        bucket = new Entry(key, hash, value) { Next = bucket };
        _count++;
    }

    private sealed class Entry(byte[] key, uint hash, PdfName value)
    {
        public byte[] Key { get; } = key;

        public uint Hash { get; } = hash;

        public PdfName Value { get; } = value;

        public Entry? Next { get; set; }
    }
}
