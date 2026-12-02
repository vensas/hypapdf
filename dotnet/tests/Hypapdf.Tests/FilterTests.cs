using System.Text;

namespace Hypapdf.Tests;

public class FilterTests
{
    private static byte[] Decode(string dict, byte[] data, PdfReadOptions? options = null)
    {
        var pdf = TestPdf.WithPages("x");
        pdf.AddStream(40, dict, data);
        using var doc = PdfDocument.Open(pdf.Build(), options);
        return ((PdfStream)doc.GetObject(40)!).GetData();
    }

    [Fact]
    public void Flate()
    {
        var data = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("flate ", 1000)));
        Assert.Equal(data, Decode("/Filter /FlateDecode", TestPdf.Deflate(data)));
    }

    [Fact]
    public void FlateWithoutZlibHeaderOrWithBadChecksum()
    {
        var data = Encoding.ASCII.GetBytes("raw deflate data");
        var zlib = TestPdf.Deflate(data);
        Assert.Equal(data, Decode("/Filter /FlateDecode", zlib[2..^4]));
        zlib[^1] ^= 0xFF;
        Assert.Equal(data, Decode("/Filter /FlateDecode", zlib));
    }

    [Fact]
    public void FlateTruncatedReturnsWhatDecodes()
    {
        var data = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 2000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var zlib = TestPdf.Deflate(data);
        var decoded = Decode("/Filter /FlateDecode", zlib[..(zlib.Length / 2)]);
        Assert.True(decoded.Length > 0);
        Assert.Equal(data.AsSpan(0, decoded.Length).ToArray(), decoded);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(FlateSize - 1)]
    [InlineData(FlateSize)]
    [InlineData(FlateSize + 1)]
    [InlineData(int.MaxValue)]
    public void FlateSizeHintNeverChangesTheOutput(int sizeHint)
    {
        var data = FlateSample();
        var decoded = Filters.Flate.Decode(TestPdf.Deflate(data), 64 * 1024 * 1024, pool: null, sizeHint);
        Assert.Equal(data, decoded.ToArray());
    }

    [Fact]
    public void FlateWithExactSizeHintFillsOneArray()
    {
        var data = FlateSample();
        var decoded = Filters.Flate.Decode(TestPdf.Deflate(data), 64 * 1024 * 1024, pool: null, FlateSize);
        Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(decoded, out var segment));
        Assert.Equal(FlateSize, segment.Array!.Length);
        Assert.Equal(0, segment.Offset);
    }

    [Fact]
    public void FlateOutputThatFitsTheBufferExactlyIsNotGrown()
    {
        var data = FlateSample();
        var compressed = TestPdf.Deflate(data);
        var before = GC.GetAllocatedBytesForCurrentThread();
        _ = Filters.Flate.Decode(compressed, 64 * 1024 * 1024, pool: null, FlateSize);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < FlateSize * 1.2, $"allocated {allocated} bytes for {FlateSize}");
    }

    [Fact]
    public void FlateSizeHintOfATinyStreamDoesNotReserveTheClaimedSize()
    {
        var compressed = TestPdf.Deflate("tiny"u8.ToArray());
        var before = GC.GetAllocatedBytesForCurrentThread();
        var decoded = Filters.Flate.Decode(compressed, 256 * 1024 * 1024, pool: null, 200 * 1024 * 1024);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("tiny"u8.ToArray(), decoded.ToArray());
        Assert.True(allocated < 1024 * 1024, $"allocated {allocated} bytes");
    }

    [Fact]
    public void FlateSizeHintDoesNotLiftTheLimit()
    {
        var zeros = TestPdf.Deflate(new byte[4 * 1024 * 1024]);
        Assert.Throws<PdfFormatException>(() => Filters.Flate.Decode(zeros, 1024 * 1024, pool: null, 8 * 1024 * 1024));
        Assert.Equal(1024 * 1024, Filters.Flate.Decode(TestPdf.Deflate(new byte[1024 * 1024]), 1024 * 1024, pool: null, 8 * 1024 * 1024).Length);
    }

    [Theory]
    [InlineData("/Filter /FlateDecode", false)]
    [InlineData("/Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 3 >>", true)]
    [InlineData("/Filter [/AHx /Fl]", false)]
    public void StreamDecoderSizeHintMatchesGetData(string dict, bool predictor)
    {
        var rows = predictor ? new byte[] { 0, 1, 2, 3, 2, 1, 1, 1 } : FlateSample();
        var data = TestPdf.Deflate(rows);
        if (dict.Contains("AHx", StringComparison.Ordinal))
        {
            data = Encoding.ASCII.GetBytes(Convert.ToHexString(data) + ">");
        }

        var pdf = TestPdf.WithPages("x");
        pdf.AddStream(40, dict, data);
        using var doc = PdfDocument.Open(pdf.Build());
        var stream = (PdfStream)doc.GetObject(40)!;
        Assert.Equal(stream.GetData(), Filters.StreamDecoder.Decode(stream, stream.Store, sizeHint: 7));
        Assert.Equal(stream.GetData(), Filters.StreamDecoder.Decode(stream, stream.Store, sizeHint: 1 << 20));
    }

    private const int FlateSize = 300_000;

    private static byte[] FlateSample()
    {
        var data = new byte[FlateSize];
        var random = new Random(5);
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(i % 251 < 200 ? i % 7 : random.Next(256));
        }

        return data;
    }

    [Fact]
    public void DecompressionBombIsStopped()
    {
        var zeros = TestPdf.Deflate(new byte[4 * 1024 * 1024]);
        var options = new PdfReadOptions { MaxDecodedStreamBytes = 1024 * 1024 };
        Assert.Throws<PdfFormatException>(() => Decode("/Filter /FlateDecode", zeros, options));
    }

    [Fact]
    public void FilterChains()
    {
        var data = Encoding.ASCII.GetBytes("chained filters");
        var hex = Encoding.ASCII.GetBytes(Convert.ToHexString(TestPdf.Deflate(data)) + ">");
        Assert.Equal(data, Decode("/Filter [/AHx /Fl]", hex));
    }

    [Fact]
    public void AsciiHex()
    {
        Assert.Equal("Hi!"u8.ToArray(), Decode("/Filter /ASCIIHexDecode", Encoding.ASCII.GetBytes("48 69\n21>")));
        Assert.Equal(new byte[] { 0xA0 }, Decode("/Filter /ASCIIHexDecode", Encoding.ASCII.GetBytes("A>")));
    }

    [Fact]
    public void Ascii85()
    {
        Assert.Equal("Man is distinguished"u8.ToArray(), Decode("/Filter /ASCII85Decode", Encoding.ASCII.GetBytes("<~9jqo^BlbD-BleB1DJ+*+F(f,q~>")));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 1 }, Decode("/Filter /A85", Encoding.ASCII.GetBytes("z!<~>")));
    }

    [Fact]
    public void RunLength()
    {
        Assert.Equal("abcccc"u8.ToArray(), Decode("/Filter /RunLengthDecode", [1, (byte)'a', (byte)'b', 253, (byte)'c', 128]));
    }

    [Fact]
    public void Lzw()
    {
        byte[] encoded = [0x80, 0x0B, 0x60, 0x50, 0x22, 0x0C, 0x0C, 0x85, 0x01];
        Assert.Equal(new byte[] { 45, 45, 45, 45, 45, 65, 45, 45, 45, 66 }, Decode("/Filter /LZWDecode", encoded));
    }

    [Fact]
    public void PngAndTiffPredictors()
    {
        byte[] rows = [2, 1, 2, 3, 2, 1, 1, 1];
        Assert.Equal(new byte[] { 1, 2, 3, 2, 3, 4 }, Decode("/Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 3 >>", TestPdf.Deflate(rows)));
        Assert.Equal(new byte[] { 5, 6, 7, 10, 0, 0 }, Decode("/Filter /FlateDecode /DecodeParms << /Predictor 15 /Columns 3 >>", TestPdf.Deflate([1, 5, 1, 1, 0, 10, 0, 0])));
        byte[] tiff = [10, 1, 1, 20, 2, 2];
        Assert.Equal(new byte[] { 10, 11, 12, 20, 22, 24 }, Decode("/Filter /FlateDecode /DecodeParms << /Predictor 2 /Columns 3 >>", TestPdf.Deflate(tiff)));
    }

    [Fact]
    public void PaethAndAveragePredictors()
    {
        byte[] input = [3, 10, 20, 4, 1, 1];
        Assert.Equal(new byte[] { 10, 25, 11, 26 }, Decode("/Filter /FlateDecode /DecodeParms << /Predictor 13 /Columns 2 >>", TestPdf.Deflate(input)));
    }

    [Fact]
    public void ImageFiltersAreLeftEncoded()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        Assert.Equal(jpeg, Decode("/Filter /DCTDecode", jpeg));
        Assert.Equal(jpeg, Decode("/Filter [/FlateDecode /DCTDecode]", TestPdf.Deflate(jpeg)));
    }

    [Fact]
    public void RawDataIsExposed()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.AddStream(40, "/Filter /FlateDecode", TestPdf.Deflate("abc"u8.ToArray()));
        using var doc = PdfDocument.Open(pdf.Build());
        var stream = (PdfStream)doc.GetObject(40)!;
        Assert.Equal(TestPdf.Deflate("abc"u8.ToArray()), stream.GetRawData().ToArray());
        Assert.Equal(40, stream.ObjectNumber);
        Assert.Contains("stream", stream.ToString(), StringComparison.Ordinal);
    }
}
