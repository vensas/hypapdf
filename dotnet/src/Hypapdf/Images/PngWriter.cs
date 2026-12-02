using System.Buffers.Binary;
using System.IO.Compression;

namespace Hypapdf;

/// <summary>Writes the samples of a raw PDF image as a PNG file (gray, RGB or palette).</summary>
internal static class PngWriter
{
    private const long MaxPixels = 64L * 1024 * 1024;
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>True if <see cref="Encode"/> can convert the image, judged from its dictionary before decoding it.</summary>
    public static bool CanEncode(PdfImage image, PdfObject? colorSpace, PdfDictionary resources)
    {
        if (image.Width <= 0 || image.Height <= 0 || (long)image.Width * image.Height > MaxPixels || image.BitsPerComponent is not (1 or 2 or 4 or 8 or 16))
        {
            return false;
        }

        return image.IsMask || ColorSpaces.PngFamily(colorSpace, resources) switch
        {
            "DeviceGray" or "DeviceRGB" or "DeviceCMYK" => true,
            "Indexed" => image.BitsPerComponent <= 8,
            _ => false,
        };
    }

    /// <summary>The size of the image's samples as the PDF specification defines it: whole bytes per row, times the rows.</summary>
    public static int SampleBytes(PdfImage image)
    {
        var components = image.IsMask ? 1 : image.Components;
        var bytes = (((long)image.Width * components * image.BitsPerComponent) + 7) / 8 * image.Height;
        return (int)Math.Min(bytes, int.MaxValue);
    }

    public static byte[]? Encode(PdfImage image, ReadOnlyMemory<byte> samples, PdfObject? colorSpace, PdfDictionary resources)
    {
        if (!CanEncode(image, colorSpace, resources))
        {
            return null;
        }

        int w = image.Width, h = image.Height, bpc = image.BitsPerComponent;
        var decode = image.Stream.Dictionary.GetArray("Decode");
        var inverted = decode is { Count: >= 2 } && decode.GetNumber(0) > decode.GetNumber(1);
        if (image.IsMask)
        {
            return Write(w, h, bpc, colorType: 0, null, z => CopyRows(z, samples, w, h, 1, bpc, inverted));
        }

        switch (ColorSpaces.PngFamily(colorSpace, resources))
        {
            case "DeviceGray":
                return Write(w, h, bpc, 0, null, z => CopyRows(z, samples, w, h, 1, bpc, inverted));
            case "DeviceRGB" when bpc is 8 or 16:
                return Write(w, h, bpc, 2, null, z => CopyRows(z, samples, w, h, 3, bpc, invert: false));
            case "DeviceRGB":
                return Write(w, h, 8, 2, null, z => ExpandRows(z, samples, w, h, 3, bpc, cmyk: false));
            case "DeviceCMYK":
                return Write(w, h, 8, 2, null, z => ExpandRows(z, samples, w, h, 4, bpc, cmyk: true));
            case "Indexed":
                var palette = Palette(ColorSpaces.Resolve(colorSpace, resources) as PdfArray, resources);
                return palette is null ? null : Write(w, h, bpc, 3, palette, z => CopyRows(z, samples, w, h, 1, bpc, invert: false));
            default:
                return null;
        }
    }

    private static void CopyRows(Stream z, ReadOnlyMemory<byte> memory, int w, int h, int components, int bpc, bool invert)
    {
        var samples = memory.Span;
        var rowBytes = (int)(((long)w * components * bpc + 7) / 8);
        byte[]? row = null;
        for (var y = 0; y < h; y++)
        {
            z.WriteByte(0);
            var start = (long)y * rowBytes;
            if (!invert && start + rowBytes <= samples.Length)
            {
                z.Write(samples.Slice((int)start, rowBytes));
                continue;
            }

            row ??= new byte[rowBytes];
            var available = start < samples.Length ? (int)Math.Min(rowBytes, samples.Length - start) : 0;
            samples.Slice((int)Math.Min(start, samples.Length), available).CopyTo(row);
            row.AsSpan(available).Clear();
            if (invert)
            {
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = (byte)~row[i];
                }
            }

            z.Write(row);
        }
    }

    private static void ExpandRows(Stream z, ReadOnlyMemory<byte> memory, int w, int h, int components, int bpc, bool cmyk)
    {
        var samples = memory.Span;
        var rowBytes = (int)(((long)w * components * bpc + 7) / 8);
        var max = (double)((1 << bpc) - 1);
        var values = new double[components];
        var row = new byte[w * 3];
        for (var y = 0; y < h; y++)
        {
            var bitBase = (long)y * rowBytes * 8;
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < components; c++)
                {
                    values[c] = Sample(samples, bitBase + (((long)x * components) + c) * bpc, bpc) / max;
                }

                var (r, g, b) = cmyk ? CmykToRgb(values) : ToRgbIdentity(values);
                row[x * 3] = r;
                row[(x * 3) + 1] = g;
                row[(x * 3) + 2] = b;
            }

            z.WriteByte(0);
            z.Write(row);
        }
    }

    private static int Sample(ReadOnlySpan<byte> data, long bit, int bpc)
    {
        if (bpc == 8)
        {
            var at = bit >> 3;
            return at < data.Length ? data[(int)at] : 0;
        }

        if (bpc == 16)
        {
            var at = bit / 8;
            return at + 1 < data.Length ? (data[(int)at] << 8) | data[(int)at + 1] : 0;
        }

        var value = 0;
        for (var i = 0; i < bpc; i++, bit++)
        {
            var at = bit >> 3;
            var b = at < data.Length ? (data[(int)at] >> (7 - (int)(bit & 7))) & 1 : 0;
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

    private static byte[] Write(int w, int h, int depth, byte colorType, byte[]? palette, Action<Stream> writeRows)
    {
        using var data = new MemoryStream();
        using (var z = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
        {
            writeRows(z);
        }

        using var output = new MemoryStream((int)Math.Min(int.MaxValue - 1024, data.Length + (palette?.Length ?? 0) + 64));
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

        Chunk(output, "IDAT"u8, data.GetBuffer().AsSpan(0, (int)data.Length));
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
