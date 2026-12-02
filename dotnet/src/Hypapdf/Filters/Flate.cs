using System.IO.Compression;

namespace Hypapdf.Filters;

/// <summary>
/// FlateDecode. The zlib header and checksum are skipped and the deflate data is inflated directly, so streams with a
/// wrong or missing checksum, a missing header or a truncated end still yield the bytes that could be decoded.
/// </summary>
internal static class Flate
{
    private const int MaxDeflateRatio = 1032;

    public static ReadOnlyMemory<byte> Decode(ReadOnlyMemory<byte> data, int max) => Decode(data, max, pool: null);

    /// <summary>
    /// Inflates into a buffer rented from <paramref name="pool"/> (or a new array when it is null). A positive
    /// <paramref name="sizeHint"/> is the expected output size: the buffer starts at that size, so output of exactly
    /// that size is returned as a whole array without growing or copying.
    /// </summary>
    public static ReadOnlyMemory<byte> Decode(ReadOnlyMemory<byte> data, int max, System.Buffers.ArrayPool<byte>? pool, int sizeHint = 0)
    {
        var span = data.Span;
        var start = 0;
        if (span.Length >= 2 && (span[0] & 0x0F) == 8 && (span[0] >> 4) <= 7 && ((span[0] << 8) | span[1]) % 31 == 0)
        {
            start = (span[1] & 0x20) != 0 ? 6 : 2;
        }

        if (start >= span.Length)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var input = new ReadOnlyMemoryStream(data[start..]);
        using var inflater = new DeflateStream(input, CompressionMode.Decompress);
        var buffer = Allocate(InitialCapacity(data.Length - start, max, sizeHint), pool);
        var length = 0;
        try
        {
            while (true)
            {
                var limit = Math.Min(buffer.Length, max);
                if (length == limit)
                {
                    var next = inflater.ReadByte();
                    if (next < 0)
                    {
                        break;
                    }

                    if (length >= max)
                    {
                        throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
                    }

                    var grown = Allocate((int)Math.Min(max, (long)buffer.Length * 2), pool);
                    buffer.AsSpan(0, length).CopyTo(grown);
                    pool?.Return(buffer);
                    buffer = grown;
                    buffer[length++] = (byte)next;
                    continue;
                }

                var read = inflater.Read(buffer, length, limit - length);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }
        }
        catch (InvalidDataException)
        {
        }

        return buffer.AsMemory(0, length);
    }

    // A hint is trusted only up to the most deflate can expand its input, so a tiny stream cannot reserve a huge buffer.
    private static int InitialCapacity(int compressed, int max, int sizeHint)
    {
        var capacity = sizeHint > 0
            ? Math.Min(sizeHint, ((long)compressed * MaxDeflateRatio) + 1024)
            : Math.Max(4096L, (long)compressed * 4);
        return (int)Math.Clamp(capacity, 1, max);
    }

    private static byte[] Allocate(int size, System.Buffers.ArrayPool<byte>? pool) =>
        pool is null ? GC.AllocateUninitializedArray<byte>(size) : pool.Rent(size);
}

/// <summary>A read-only, seekable stream over memory, without copying it.</summary>
internal sealed class ReadOnlyMemoryStream(ReadOnlyMemory<byte> data) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => data.Length;

    public override long Position
    {
        get => _position;
        set => _position = (int)Math.Clamp(value, 0, data.Length);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var n = Math.Min(buffer.Length, data.Length - _position);
        if (n <= 0)
        {
            return 0;
        }

        data.Span.Slice(_position, n).CopyTo(buffer);
        _position += n;
        return n;
    }

    public override int ReadByte() => _position < data.Length ? data.Span[_position++] : -1;

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => data.Length + offset,
        };
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
