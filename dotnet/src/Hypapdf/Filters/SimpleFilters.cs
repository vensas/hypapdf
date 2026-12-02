using Hypapdf.Internal;

namespace Hypapdf.Filters;

internal static class AsciiFilters
{
    public static byte[] DecodeHex(ReadOnlySpan<byte> data)
    {
        var end = data.IndexOf((byte)'>');
        return Lexer.DecodeHex(end >= 0 ? data[..end] : data);
    }

    public static byte[] Decode85(ReadOnlySpan<byte> data, int max)
    {
        if (data.StartsWith("<~"u8))
        {
            data = data[2..];
        }

        var output = new List<byte>(data.Length * 4 / 5 + 4);
        Span<int> group = stackalloc int[5];
        var n = 0;
        foreach (var b in data)
        {
            if (b == '~')
            {
                break;
            }

            if (Chars.IsWhitespace(b))
            {
                continue;
            }

            if (b == 'z' && n == 0)
            {
                output.AddRange([0, 0, 0, 0]);
                continue;
            }

            if (b is < (byte)'!' or > (byte)'u')
            {
                continue;
            }

            group[n++] = b - '!';
            if (n == 5)
            {
                Emit(output, group, 4);
                n = 0;
                if (output.Count > max)
                {
                    throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
                }
            }
        }

        if (n > 1)
        {
            for (var i = n; i < 5; i++)
            {
                group[i] = 84;
            }

            Emit(output, group, n - 1);
        }

        return [.. output];
    }

    private static void Emit(List<byte> output, Span<int> group, int count)
    {
        var value = 0u;
        foreach (var digit in group)
        {
            value = unchecked((value * 85) + (uint)digit);
        }

        for (var i = 0; i < count; i++)
        {
            output.Add((byte)(value >> (24 - (8 * i))));
        }
    }
}

internal static class RunLength
{
    public static byte[] Decode(ReadOnlySpan<byte> data, int max)
    {
        var output = new List<byte>(data.Length * 2);
        var i = 0;
        while (i < data.Length)
        {
            var len = data[i++];
            if (len == 128)
            {
                break;
            }

            if (len < 128)
            {
                var count = Math.Min(len + 1, data.Length - i);
                for (var k = 0; k < count; k++)
                {
                    output.Add(data[i + k]);
                }

                i += count;
            }
            else if (i < data.Length)
            {
                var b = data[i++];
                for (var k = 0; k < 257 - len; k++)
                {
                    output.Add(b);
                }
            }

            if (output.Count > max)
            {
                throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
            }
        }

        return [.. output];
    }
}

internal static class Lzw
{
    public static byte[] Decode(ReadOnlySpan<byte> data, long earlyChange, int max)
    {
        var early = earlyChange == 0 ? 0 : 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var lengths = new int[4096];
        for (var i = 0; i < 256; i++)
        {
            prefix[i] = -1;
            suffix[i] = (byte)i;
            lengths[i] = 1;
        }

        var output = new List<byte>(data.Length * 3);
        var stack = new byte[4096];
        var next = 258;
        var width = 9;
        var previous = -1;
        var bitBuffer = 0;
        var bitCount = 0;
        var pos = 0;
        while (true)
        {
            while (bitCount < width && pos < data.Length)
            {
                bitBuffer = (bitBuffer << 8) | data[pos++];
                bitCount += 8;
            }

            if (bitCount < width)
            {
                break;
            }

            var code = (bitBuffer >> (bitCount - width)) & ((1 << width) - 1);
            bitCount -= width;
            if (code == 256)
            {
                next = 258;
                width = 9;
                previous = -1;
                continue;
            }

            if (code == 257)
            {
                break;
            }

            int first;
            if (previous < 0)
            {
                if (code > 255)
                {
                    break;
                }

                output.Add((byte)code);
                previous = code;
                continue;
            }

            var entry = code < next ? code : previous;
            var sp = 0;
            for (var c = entry; c >= 0 && sp < stack.Length; c = prefix[c])
            {
                stack[sp++] = suffix[c];
            }

            first = stack[sp - 1];
            for (var k = sp - 1; k >= 0; k--)
            {
                output.Add(stack[k]);
            }

            if (code >= next)
            {
                output.Add((byte)first);
            }

            if (next < 4096)
            {
                prefix[next] = previous;
                suffix[next] = (byte)first;
                lengths[next] = lengths[previous] + 1;
                next++;
            }

            if (next + early >= (1 << width) && width < 12)
            {
                width++;
            }

            previous = code;
            if (output.Count > max)
            {
                throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
            }
        }

        return [.. output];
    }
}

internal static class Predictor
{
    /// <summary>True if the parameters name a TIFF or PNG predictor, whose output is always a new array.</summary>
    public static bool IsActive(PdfDictionary parms) => parms.GetInteger(PdfName.Predictor, 1) > 1;

    public static ReadOnlyMemory<byte> Apply(ReadOnlyMemory<byte> data, PdfDictionary parms, int max)
    {
        var predictor = parms.GetInteger(PdfName.Predictor, 1);
        if (predictor <= 1)
        {
            return data;
        }

        var (rowBytes, bytesPerPixel, bpc) = Layout(parms);
        var input = data.Span;
        if (predictor == 2)
        {
            var output = input.ToArray();
            Tiff(output, rowBytes, bytesPerPixel, bpc);
            return output;
        }

        var rows = PngRowCount(input.Length, rowBytes, max);
        var png = new byte[rows * rowBytes];
        var length = Png(input, png, rows, rowBytes, bytesPerPixel);
        return length == png.Length ? png : png.AsSpan(0, length).ToArray();
    }

    /// <summary>The size of the predicted data for <paramref name="decodedSize"/> bytes of output (PNG adds a filter byte per row).</summary>
    public static int PredictedSize(PdfDictionary parms, int decodedSize)
    {
        if (parms.GetInteger(PdfName.Predictor, 1) == 2)
        {
            return decodedSize;
        }

        var rowBytes = Layout(parms).RowBytes;
        var rows = ((long)decodedSize + rowBytes - 1) / rowBytes;
        return (int)Math.Min(int.MaxValue, rows * (rowBytes + 1));
    }

    /// <summary>
    /// Undoes the predictor in the buffer that holds the predicted data, which the caller owns. Each output row lies at
    /// or before its input row, so one forward pass is safe. Falls back to <see cref="Apply"/> when the buffer is too
    /// small for the padded output.
    /// </summary>
    public static ReadOnlyMemory<byte> ApplyInPlace(ReadOnlyMemory<byte> data, PdfDictionary parms, int max)
    {
        var predictor = parms.GetInteger(PdfName.Predictor, 1);
        if (predictor <= 1 || !System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var segment) || segment.Offset != 0)
        {
            return Apply(data, parms, max);
        }

        var buffer = segment.Array!;
        var (rowBytes, bytesPerPixel, bpc) = Layout(parms);
        if (predictor == 2)
        {
            Tiff(buffer.AsSpan(0, data.Length), rowBytes, bytesPerPixel, bpc);
            return data;
        }

        var rows = PngRowCount(data.Length, rowBytes, max);
        if ((long)rows * rowBytes > buffer.Length)
        {
            return Apply(data, parms, max);
        }

        var length = Png(buffer.AsSpan(0, data.Length), buffer.AsSpan(0, rows * rowBytes), rows, rowBytes, bytesPerPixel);
        return buffer.AsMemory(0, length);
    }

    private static (int RowBytes, int BytesPerPixel, int Bpc) Layout(PdfDictionary parms)
    {
        var colors = (int)Math.Clamp(parms.GetInteger(PdfName.Colors, 1), 1, 32);
        var bpc = (int)Math.Clamp(parms.GetInteger(PdfName.BitsPerComponent, 8), 1, 16);
        var columns = (int)Math.Clamp(parms.GetInteger(PdfName.Columns, 1), 1, 1 << 20);
        return ((int)(((long)colors * bpc * columns + 7) / 8), Math.Max(1, (colors * bpc + 7) / 8), bpc);
    }

    private static int PngRowCount(int inputLength, int rowBytes, int max)
    {
        var rows = (int)(((long)inputLength + rowBytes) / (rowBytes + 1));
        if ((long)rows * rowBytes > max)
        {
            throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
        }

        return rows;
    }

    // Input and output may be the same memory, with every output row at or before its input row.
    private static int Png(ReadOnlySpan<byte> input, Span<byte> output, int rows, int rowBytes, int bpp)
    {
        var outPos = 0;
        var inPos = 0;
        for (var row = 0; row < rows && inPos < input.Length; row++)
        {
            var filter = input[inPos++];
            var count = Math.Min(rowBytes, input.Length - inPos);
            var current = output.Slice(outPos, rowBytes);
            input.Slice(inPos, count).CopyTo(current);
            current[count..].Clear();
            inPos += count;
            Unfilter(filter, current, row > 0 ? output.Slice(outPos - rowBytes, rowBytes) : default, Math.Min(bpp, rowBytes));
            outPos += rowBytes;
        }

        return outPos;
    }

    private static void Unfilter(byte filter, Span<byte> current, ReadOnlySpan<byte> prior, int bpp)
    {
        var n = current.Length;
        switch (filter)
        {
            case 1:
                Sub(current, bpp);
                break;
            case 2 when !prior.IsEmpty:
                var v = 0;
                if (System.Numerics.Vector.IsHardwareAccelerated)
                {
                    var width = System.Numerics.Vector<byte>.Count;
                    for (; v + width <= n; v += width)
                    {
                        (new System.Numerics.Vector<byte>(current[v..]) + new System.Numerics.Vector<byte>(prior[v..])).CopyTo(current[v..]);
                    }
                }

                for (; v < n; v++)
                {
                    current[v] += prior[v];
                }

                break;
            case 3:
                if (prior.IsEmpty)
                {
                    for (var i = bpp; i < n; i++)
                    {
                        current[i] += (byte)(current[i - bpp] >> 1);
                    }

                    break;
                }

                for (var i = 0; i < bpp; i++)
                {
                    current[i] += (byte)(prior[i] >> 1);
                }

                for (var i = bpp; i < n; i++)
                {
                    current[i] += (byte)((current[i - bpp] + prior[i]) >> 1);
                }

                break;
            case 4:
                if (prior.IsEmpty)
                {
                    for (var i = bpp; i < n; i++)
                    {
                        current[i] += current[i - bpp];
                    }

                    break;
                }

                for (var i = 0; i < bpp; i++)
                {
                    current[i] += prior[i];
                }

                for (var i = bpp; i < n; i++)
                {
                    int a = current[i - bpp], b = prior[i], c = prior[i - bpp];
                    var pa = Math.Abs(b - c);
                    var pb = Math.Abs(a - c);
                    var pc = Math.Abs(a + b - c - c);
                    current[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }

                break;
        }
    }

    // The running sums stay in registers for the common pixel sizes; reloading them from the row costs a store-to-load
    // round trip per byte.
    private static void Sub(Span<byte> row, int bpp)
    {
        var n = row.Length;
        var i = bpp;
        switch (bpp)
        {
            case 1:
                for (var a = row[0]; i < n; i++)
                {
                    row[i] = a += row[i];
                }

                return;
            case 3:
            {
                byte a = row[0], b = row[1], c = row[2];
                for (; i + 2 < n; i += 3)
                {
                    row[i] = a += row[i];
                    row[i + 1] = b += row[i + 1];
                    row[i + 2] = c += row[i + 2];
                }

                break;
            }

            case 4:
            {
                byte a = row[0], b = row[1], c = row[2], d = row[3];
                for (; i + 3 < n; i += 4)
                {
                    row[i] = a += row[i];
                    row[i + 1] = b += row[i + 1];
                    row[i + 2] = c += row[i + 2];
                    row[i + 3] = d += row[i + 3];
                }

                break;
            }
        }

        for (; i < n; i++)
        {
            row[i] += row[i - bpp];
        }
    }

    private static void Tiff(Span<byte> output, int rowBytes, int bpp, int bpc)
    {
        if (bpc != 8)
        {
            return;
        }

        for (var start = 0; start < output.Length; start += rowBytes)
        {
            var end = Math.Min(output.Length, start + rowBytes);
            for (var i = start + bpp; i < end; i++)
            {
                output[i] += output[i - bpp];
            }
        }
    }
}
