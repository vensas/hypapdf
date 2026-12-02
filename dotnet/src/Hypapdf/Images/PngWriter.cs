using System.Buffers.Binary;
using System.IO.Compression;

namespace Hypapdf;

/// <summary>Writes the samples of a raw PDF image as a PNG file (gray, RGB or palette).</summary>
internal static class PngWriter
{
    private const long MaxPixels = 64L * 1024 * 1024;
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[]? Encode(PdfImage image, byte[] samples, PdfObject? colorSpace, PdfDictionary resources)
    {
        int w = image.Width, h = image.Height, bpc = image.BitsPerComponent;
        if ((long)w * h > MaxPixels || bpc is not (1 or 2 or 4 or 8 or 16))
        {
            return null;
        }

        var decode = image.Stream.Dictionary.GetArray("Decode");
        var inverted = decode is { Count: >= 2 } && decode.GetNumber(0) > decode.GetNumber(1);
        if (image.IsMask)
        {
            return Write(w, h, bpc, colorType: 0, Rows(samples, w, h, 1, bpc, invert: inverted), null);
        }

        var family = ColorSpaces.PngFamily(colorSpace, resources);
        switch (family)
        {
            case "DeviceGray":
                return Write(w, h, bpc, 0, Rows(samples, w, h, 1, bpc, inverted), null);
            case "DeviceRGB" when bpc is 8 or 16:
                return Write(w, h, bpc, 2, Rows(samples, w, h, 3, bpc, invert: false), null);
            case "DeviceRGB":
                return Write(w, h, 8, 2, Expand(samples, w, h, 3, bpc, ToRgbIdentity), null);
            case "DeviceCMYK":
                return Write(w, h, 8, 2, Expand(samples, w, h, 4, bpc, CmykToRgb), null);
            case "Indexed" when bpc <= 8:
                var palette = Palette(ColorSpaces.Resolve(colorSpace, resources) as PdfArray, resources);
                return palette is null ? null : Write(w, h, bpc, 3, Rows(samples, w, h, 1, bpc, invert: false), palette);
            default:
                return null;
        }
    }

    private static byte[][] Rows(byte[] samples, int w, int h, int components, int bpc, bool invert)
    {
        var rowBytes = (int)(((long)w * components * bpc + 7) / 8);
        var rows = new byte[h][];
        for (var y = 0; y < h; y++)
        {
            var row = new byte[rowBytes];
            var start = (long)y * rowBytes;
            if (start < samples.Length)
            {
                samples.AsSpan((int)start, (int)Math.Min(rowBytes, samples.Length - start)).CopyTo(row);
            }

            if (invert)
            {
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = (byte)~row[i];
                }
            }

            rows[y] = row;
        }

        return rows;
    }

    private static byte[][] Expand(byte[] samples, int w, int h, int components, int bpc, Func<double[], (byte R, byte G, byte B)> convert)
    {
        var rowBytes = (int)(((long)w * components * bpc + 7) / 8);
        var max = (1 << bpc) - 1;
        var values = new double[components];
        var rows = new byte[h][];
        for (var y = 0; y < h; y++)
        {
            var row = new byte[w * 3];
            var bitBase = (long)y * rowBytes * 8;
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < components; c++)
                {
                    values[c] = Sample(samples, bitBase + (((long)x * components) + c) * bpc, bpc) / (double)max;
                }

                var (r, g, b) = convert(values);
                row[x * 3] = r;
                row[(x * 3) + 1] = g;
                row[(x * 3) + 2] = b;
            }

            rows[y] = row;
        }

        return rows;
    }

    private static int Sample(byte[] data, long bit, int bpc)
    {
        if (bpc == 16)
        {
            var at = bit / 8;
            return at + 1 < data.Length ? (data[at] << 8) | data[at + 1] : 0;
        }

        var value = 0;
        for (var i = 0; i < bpc; i++, bit++)
        {
            var at = bit >> 3;
            var b = at < data.Length ? (data[at] >> (7 - (int)(bit & 7))) & 1 : 0;
            value = (value << 1) | b;
        }

        return value;
    }

    private static (byte, byte, byte) ToRgbIdentity(double[] v) => (ToByte(v[0]), ToByte(v[1]), ToByte(v[2]));

    private static (byte, byte, byte) CmykToRgb(double[] v)
    {
        var k = 1 - v[3];
        return (ToByte((1 - v[0]) * k), ToByte((1 - v[1]) * k), ToByte((1 - v[2]) * k));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255), 0, 255);

    private static byte[]? Palette(PdfArray? indexed, PdfDictionary resources)
    {
        if (indexed is null || indexed.Count < 4)
        {
            return null;
        }

        var baseSpace = indexed.Get(1);
        var hival = (int)Math.Clamp(indexed.GetNumber(2), 0, 255);
        var lookup = indexed.Get(3) switch
        {
            PdfString s => s.Bytes,
            PdfStream st => st.GetData(),
            _ => null,
        };
        if (lookup is null)
        {
            return null;
        }

        var family = ColorSpaces.PngFamily(baseSpace, resources);
        var components = ColorSpaces.Components(baseSpace, resources);
        var palette = new byte[(hival + 1) * 3];
        for (var i = 0; i <= hival; i++)
        {
            byte Get(int c) => i * components + c < lookup.Length ? lookup[(i * components) + c] : (byte)0;
            switch (family)
            {
                case "DeviceGray":
                    palette[i * 3] = palette[(i * 3) + 1] = palette[(i * 3) + 2] = Get(0);
                    break;
                case "DeviceCMYK":
                    var (r, g, b) = CmykToRgb([Get(0) / 255.0, Get(1) / 255.0, Get(2) / 255.0, Get(3) / 255.0]);
                    palette[i * 3] = r;
                    palette[(i * 3) + 1] = g;
                    palette[(i * 3) + 2] = b;
                    break;
                case "DeviceRGB":
                    palette[i * 3] = Get(0);
                    palette[(i * 3) + 1] = Get(1);
                    palette[(i * 3) + 2] = Get(2);
                    break;
                default:
                    return null;
            }
        }

        return palette;
    }

    private static byte[] Write(int w, int h, int depth, byte colorType, byte[][] rows, byte[]? palette)
    {
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, w);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), h);
        header[8] = (byte)depth;
        header[9] = colorType;
        Chunk(output, "IHDR"u8, header);
        if (palette is not null)
        {
            Chunk(output, "PLTE"u8, palette);
        }

        using (var data = new MemoryStream())
        {
            using (var z = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
            {
                foreach (var row in rows)
                {
                    z.WriteByte(0);
                    z.Write(row);
                }
            }

            Chunk(output, "IDAT"u8, data.ToArray());
        }

        Chunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        output.Write(type);
        output.Write(data);
        var crc = Crc(Crc(0xFFFFFFFF, type), data) ^ 0xFFFFFFFF;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
