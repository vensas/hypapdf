using System.IO.Compression;
using System.Text;

namespace Hypapdf.Fonts;

/// <summary>
/// Maps the CIDs of the Adobe CJK character collections to Unicode, from Adobe's ToUnicode mapping resources
/// (<c>Adobe-Japan1-UCS2</c> and so on; see <c>scripts/generate-font-tables.mjs</c> for the format). A table is
/// decoded on first use; the string of a CID is created on its first lookup and then shared.
/// </summary>
internal sealed class CidToUnicode
{
    private const int MultiFlag = 1 << 30;
    private const int MaxCids = 1 << 16;

    private static readonly string[] Orderings = ["Japan1", "GB1", "CNS1", "Korea1", "KR"];
    private static readonly CidToUnicode?[] Loaded = new CidToUnicode?[Orderings.Length];

    private readonly int[] _codePoints;
    private readonly int[][] _sequences;
    private readonly string?[] _strings;

    private CidToUnicode(int[] codePoints, int[][] sequences)
    {
        _codePoints = codePoints;
        _sequences = sequences;
        _strings = new string?[codePoints.Length];
    }

    /// <summary>The table of an Adobe collection (Japan1, GB1, CNS1, Korea1, KR), or null for any other ordering.</summary>
    public static CidToUnicode? ForOrdering(string? ordering)
    {
        var index = Array.IndexOf(Orderings, ordering);
        if (index < 0)
        {
            return null;
        }

        var table = Volatile.Read(ref Loaded[index]);
        if (table is null)
        {
            Interlocked.CompareExchange(ref Loaded[index], Load(Orderings[index]), null);
            table = Volatile.Read(ref Loaded[index]);
        }

        return table;
    }

    /// <summary>Whether an ordering is one of the collections with a table.</summary>
    public static bool IsCollection(string? ordering) => Array.IndexOf(Orderings, ordering) >= 0;

    /// <summary>Whether the table of an ordering has been decoded (for tests).</summary>
    internal static bool IsLoaded(string ordering)
    {
        var index = Array.IndexOf(Orderings, ordering);
        return index >= 0 && Volatile.Read(ref Loaded[index]) is not null;
    }

    public int Count => _codePoints.Length;

    /// <summary>The Unicode text of a CID; null if the collection does not map it.</summary>
    public string? Lookup(int cid)
    {
        if ((uint)cid >= (uint)_codePoints.Length)
        {
            return null;
        }

        var text = Volatile.Read(ref _strings[cid]);
        if (text is not null)
        {
            return text;
        }

        var value = _codePoints[cid];
        if (value == 0)
        {
            return null;
        }

        if ((value & MultiFlag) == 0)
        {
            text = value <= 0xFFFF ? CharStrings.Get(value) : char.ConvertFromUtf32(value);
        }
        else
        {
            var builder = new StringBuilder();
            foreach (var cp in _sequences[value & ~MultiFlag])
            {
                builder.Append(char.ConvertFromUtf32(cp));
            }

            text = builder.ToString();
        }

        Volatile.Write(ref _strings[cid], text);
        return text;
    }

    internal static CidToUnicode Load(string ordering)
    {
        using var resource = typeof(CidToUnicode).Assembly.GetManifestResourceStream($"Hypapdf.cid-{ordering}.bin")
            ?? throw new InvalidOperationException($"missing CID table {ordering}");
        using var inflated = new BrotliStream(resource, CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        inflated.CopyTo(buffer);
        return Decode(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    internal static CidToUnicode Decode(ReadOnlySpan<byte> data)
    {
        var pos = 0;
        var count = ReadVarint(data, ref pos);
        if (count is <= 0 or > MaxCids)
        {
            throw new InvalidDataException("bad CID table size");
        }

        var codePoints = new int[count];
        var sequences = new List<int[]>();
        var cid = 0;
        var previous = 0;
        while (pos < data.Length)
        {
            cid += ReadVarint(data, ref pos);
            var run = ReadVarint(data, ref pos);
            if (run == 0)
            {
                var sequence = new int[ReadVarint(data, ref pos)];
                for (var i = 0; i < sequence.Length; i++)
                {
                    previous += ReadZigzag(data, ref pos);
                    sequence[i] = previous;
                }

                Set(codePoints, cid++, MultiFlag | sequences.Count);
                sequences.Add(sequence);
                continue;
            }

            previous += ReadZigzag(data, ref pos);
            for (var i = 0; i < run; i++)
            {
                Set(codePoints, cid++, previous + i);
            }

            previous += run - 1;
        }

        return new CidToUnicode(codePoints, [.. sequences]);
    }

    private static void Set(int[] codePoints, int cid, int value)
    {
        if ((uint)cid >= (uint)codePoints.Length)
        {
            throw new InvalidDataException("CID out of range");
        }

        codePoints[cid] = value;
    }

    private static int ReadZigzag(ReadOnlySpan<byte> data, ref int pos)
    {
        var v = ReadVarint(data, ref pos);
        return (v >>> 1) ^ -(v & 1);
    }

    private static int ReadVarint(ReadOnlySpan<byte> data, ref int pos)
    {
        var value = 0;
        for (var shift = 0; shift < 28; shift += 7)
        {
            if (pos >= data.Length)
            {
                throw new InvalidDataException("truncated CID table");
            }

            var b = data[pos++];
            value |= (b & 0x7F) << shift;
            if (b < 0x80)
            {
                return value;
            }
        }

        throw new InvalidDataException("bad varint in CID table");
    }
}
