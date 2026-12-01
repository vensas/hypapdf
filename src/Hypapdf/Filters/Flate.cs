using System.IO.Compression;

namespace Hypapdf.Filters;

/// <summary>
/// FlateDecode. The zlib header and checksum are skipped and the deflate data is inflated directly, so streams with a
/// wrong or missing checksum, a missing header or a truncated end still yield the bytes that could be decoded.
/// </summary>
internal static class Flate
{
    public static ReadOnlyMemory<byte> Decode(ReadOnlyMemory<byte> data, int max)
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
        var capacity = (int)Math.Min(max, Math.Max(4096L, (long)(data.Length - start) * 4));
        var buffer = new byte[capacity];
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    if (buffer.Length >= max)
                    {
                        if (inflater.ReadByte() < 0)
                        {
                            break;
                        }

                        throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
                    }

                    Array.Resize(ref buffer, (int)Math.Min(max, (long)buffer.Length * 2));
                }

                var read = inflater.Read(buffer, length, buffer.Length - length);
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
