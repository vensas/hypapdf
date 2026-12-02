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

        var colors = (int)Math.Clamp(parms.GetInteger(PdfName.Colors, 1), 1, 32);
        var bpc = (int)Math.Clamp(parms.GetInteger(PdfName.BitsPerComponent, 8), 1, 16);
        var columns = (int)Math.Clamp(parms.GetInteger(PdfName.Columns, 1), 1, 1 << 20);
        var bytesPerPixel = Math.Max(1, (colors * bpc + 7) / 8);
        var rowBytes = (int)(((long)colors * bpc * columns + 7) / 8);
        var input = data.Span;
        return predictor == 2 ? Tiff(input, rowBytes, bytesPerPixel, bpc) : Png(input, rowBytes, bytesPerPixel, max);
    }

    private static byte[] Png(ReadOnlySpan<byte> input, int rowBytes, int bpp, int max)
    {
        var rows = (input.Length + rowBytes) / (rowBytes + 1);
        if ((long)rows * rowBytes > max)
        {
            throw new PdfFormatException($"A stream decodes to more than {max} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
        }

        var output = new byte[rows * rowBytes];
        var outPos = 0;
        var inPos = 0;
        for (var row = 0; row < rows && inPos < input.Length; row++)
        {
            var filter = input[inPos++];
            var count = Math.Min(rowBytes, input.Length - inPos);
            var current = output.AsSpan(outPos, rowBytes);
            input.Slice(inPos, count).CopyTo(current);
            inPos += count;
            var prior = row > 0 ? output.AsSpan(outPos - rowBytes, rowBytes) : default;
            switch (filter)
            {
                case 1:
                    for (var i = bpp; i < rowBytes; i++)
                    {
                        current[i] += current[i - bpp];
                    }

                    break;
                case 2:
                    if (row > 0)
                    {
                        for (var i = 0; i < rowBytes; i++)
                        {
                            current[i] += prior[i];
                        }
                    }

                    break;
                case 3:
                    for (var i = 0; i < rowBytes; i++)
                    {
                        var left = i >= bpp ? current[i - bpp] : 0;
                        var up = row > 0 ? prior[i] : 0;
                        current[i] += (byte)((left + up) >> 1);
                    }

                    break;
                case 4:
                    for (var i = 0; i < rowBytes; i++)
                    {
                        var a = i >= bpp ? current[i - bpp] : 0;
                        var b = row > 0 ? prior[i] : 0;
                        var c = i >= bpp && row > 0 ? prior[i - bpp] : 0;
                        var p = a + b - c;
                        var pa = Math.Abs(p - a);
                        var pb = Math.Abs(p - b);
                        var pc = Math.Abs(p - c);
                        current[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                    }

                    break;
            }

            outPos += rowBytes;
        }

        return outPos == output.Length ? output : output.AsSpan(0, outPos).ToArray();
    }

    private static byte[] Tiff(ReadOnlySpan<byte> input, int rowBytes, int bpp, int bpc)
    {
        var output = input.ToArray();
        if (bpc != 8)
        {
            return output;
        }

        for (var start = 0; start < output.Length; start += rowBytes)
        {
            var end = Math.Min(output.Length, start + rowBytes);
            for (var i = start + bpp; i < end; i++)
            {
                output[i] += output[i - bpp];
            }
        }

        return output;
    }
}
