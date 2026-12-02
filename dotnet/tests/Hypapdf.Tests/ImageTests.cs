using System.Buffers.Binary;
using System.IO.Compression;

namespace Hypapdf.Tests;

public class ImageTests
{
    /// <summary>Decodes a PNG written by Hypapdf (filter type 0 rows only) into its header and row bytes.</summary>
    private static (int Width, int Height, int Depth, int ColorType, byte[] Palette, byte[][] Rows) ReadPng(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        int w = 0, h = 0, depth = 0, colorType = 0;
        byte[] palette = [];
        var idat = new MemoryStream();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, length);
            switch (type)
            {
                case "IHDR":
                    w = BinaryPrimitives.ReadInt32BigEndian(data);
                    h = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    depth = data[8];
                    colorType = data[9];
                    break;
                case "PLTE":
                    palette = data.ToArray();
                    break;
                case "IDAT":
                    idat.Write(data);
                    break;
            }

            at += 12 + length;
        }

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var channels = colorType switch { 2 => 3, 6 => 4, 4 => 2, _ => 1 };
        var rowBytes = ((w * channels * depth) + 7) / 8;
        var rows = new byte[h][];
        for (var y = 0; y < h; y++)
        {
            Assert.Equal(0, bytes[y * (rowBytes + 1)]);
            rows[y] = bytes.AsSpan((y * (rowBytes + 1)) + 1, rowBytes).ToArray();
        }

        return (w, h, depth, colorType, palette, rows);
    }

    [Fact]
    public async Task ReadsImagesMadeByReportLab()
    {
        using var pdf = await PdfDocument.OpenAsync(Path.Combine(AppContext.BaseDirectory, "testdata", "images.pdf"));
        var images = pdf.Pages[0].GetImages();
        Assert.Equal(4, images.Count);

        var rgb = images[0];
        Assert.Equal((4, 3, 8, 3), (rgb.Width, rgb.Height, rgb.BitsPerComponent, rgb.Components));
        Assert.Equal("DeviceRGB", rgb.ColorSpace);
        Assert.Equal(PdfImageFormat.Raw, rgb.Format);
        Assert.Equal(".png", rgb.FileExtension);
        Assert.Equal(new PdfRectangle(72, 600, 112, 630), rgb.Bounds);
        Assert.False(rgb.IsInline);
        Assert.NotNull(rgb.Name);
        var png = ReadPng(rgb.ToPng()!);
        Assert.Equal((4, 3, 8, 2), (png.Width, png.Height, png.Depth, png.ColorType));
        Assert.Equal(new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 }, png.Rows[0]);

        var gray = images[1];
        Assert.Equal("DeviceGray", gray.ColorSpace);
        var grayPng = ReadPng(gray.ToPng()!);
        Assert.Equal(0, grayPng.ColorType);
        Assert.Equal(new byte[] { 0, 85 }, grayPng.Rows[0]);
        Assert.Equal(new byte[] { 170, 255 }, grayPng.Rows[1]);

        var jpeg = images[2];
        Assert.Equal(PdfImageFormat.Jpeg, jpeg.Format);
        Assert.Equal(".jpg", jpeg.FileExtension);
        Assert.Equal((16, 8), (jpeg.Width, jpeg.Height));
        var jpegBytes = jpeg.GetEncodedData();
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, jpegBytes[..2]);
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, jpegBytes[^2..]);
        Assert.Null(jpeg.ToPng());

        var inline = images[3];
        Assert.True(inline.IsInline);
        Assert.Null(inline.Name);
        Assert.Equal((2, 2), (inline.Width, inline.Height));
        Assert.Equal(new byte[] { 0, 85 }, ReadPng(inline.ToPng()!).Rows[0]);
        Assert.Equal(new PdfRectangle(72, 500, 82, 510), inline.Bounds);
        Assert.Contains("2x2", inline.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void IndexedMaskCmykAndFormImages()
    {
        var pdf = TestPdf.WithPages("q 10 0 0 10 0 0 cm /Pal Do Q q 20 0 0 20 100 100 cm /Mask Do Q /Fm Do "
            + "BI /W 2 /H 1 /CS /CMYK /BPC 8 /F /AHx ID 000000FF00FFFF00> EI "
            + "BI /W 8 /H 1 /CS /G /BPC 1 /D [1 0] ID ð EI");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /XObject << /Pal 30 0 R /Mask 31 0 R /Fm 32 0 R >> /ColorSpace << /Cs1 [/Indexed /DeviceRGB 1 <FF000000FF00>] >> >> >>");
        pdf.AddStream(30, "/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /Cs1 /BitsPerComponent 1", [0b0100_0000, 0b1000_0000]);
        pdf.AddStream(31, "/Type /XObject /Subtype /Image /Width 3 /Height 1 /ImageMask true", [0b1010_0000], deflate: true);
        pdf.AddStream(32, "/Type /XObject /Subtype /Form /BBox [0 0 1 1] /Resources << /XObject << /Inner 33 0 R >> >>", TestPdf.Ascii("q 5 0 0 5 50 50 cm /Inner Do Q"));
        pdf.AddStream(33, "/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace [/ICCBased 34 0 R] /BitsPerComponent 16", [0x12, 0x34]);
        pdf.AddStream(34, "/N 1", [0]);
        using var doc = PdfDocument.Open(pdf.Build());
        var images = doc.Pages[0].GetImages();
        Assert.Equal(5, images.Count);

        var indexed = images[0];
        Assert.Equal("Indexed DeviceRGB", indexed.ColorSpace);
        var pal = ReadPng(indexed.ToPng()!);
        Assert.Equal((3, 1), (pal.ColorType, pal.Depth));
        Assert.Equal(new byte[] { 255, 0, 0, 0, 255, 0 }, pal.Palette);
        Assert.Equal(new byte[] { 0b0100_0000 }, pal.Rows[0]);

        var mask = images[1];
        Assert.True(mask.IsMask);
        Assert.Equal("ImageMask", mask.ColorSpace);
        Assert.Equal(new PdfRectangle(100, 100, 120, 120), mask.Bounds);
        Assert.Equal(new byte[] { 0b1010_0000 }, ReadPng(mask.ToPng()!).Rows[0]);

        var icc = images[2];
        Assert.Equal("ICCBased", icc.ColorSpace);
        Assert.Equal(new PdfRectangle(50, 50, 55, 55), icc.Bounds);
        var iccPng = ReadPng(icc.ToPng()!);
        Assert.Equal((0, 16), (iccPng.ColorType, iccPng.Depth));
        Assert.Equal(new byte[] { 0x12, 0x34 }, iccPng.Rows[0]);

        var cmyk = images[3];
        Assert.Equal("DeviceCMYK", cmyk.ColorSpace);
        Assert.Equal(new byte[] { 0, 0, 0, 255, 0, 0 }, ReadPng(cmyk.ToPng()!).Rows[0]);

        var bits = images[4];
        Assert.Equal(new byte[] { 0x0F }, ReadPng(bits.ToPng()!).Rows[0]);
        Assert.Equal("Before After", TestPdfTextAround());
    }

    private static string TestPdfTextAround()
    {
        using var doc = PdfDocument.Open(TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Before) Tj ET BI /W 2 /H 1 /CS /G /BPC 8 /L 2 ID EI EI BT /F1 12 Tf 140 720 Td (After) Tj ET").Build());
        var images = doc.Pages[0].GetImages();
        Assert.Single(images);
        Assert.Equal("EI"u8.ToArray(), images[0].GetEncodedData());
        return doc.Pages[0].ExtractText();
    }

    [Fact]
    public void AnnotationImagesAreOptional()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R /Annots [30 0 R] >>");
        pdf.Add(30, "<< /Type /Annot /Subtype /Stamp /Rect [100 100 200 150] /AP << /N 31 0 R >> >>");
        pdf.AddStream(31, "/Type /XObject /Subtype /Form /BBox [0 0 10 5] /Resources << /XObject << /Logo 32 0 R >> >>", TestPdf.Ascii("q 10 0 0 5 0 0 cm /Logo Do Q"));
        pdf.AddStream(32, "/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", [128]);
        using var doc = PdfDocument.Open(pdf.Build());
        var stamp = Assert.Single(doc.Pages[0].GetImages());
        Assert.Equal(new PdfRectangle(100, 100, 200, 150), stamp.Bounds);
        Assert.Empty(doc.Pages[0].GetImages(includeAnnotations: false));
    }

    [Fact]
    public void LargeImageToPngAllocatesLittleMoreThanItsSamples()
    {
        const int w = 1500, h = 1000;
        var samples = new byte[w * h * 3];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (byte)((i / 3 % w) ^ (i / (w * 3)));
        }

        var image = SingleImage($"/Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8", samples, deflate: true);
        _ = image.ToPng();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var png = image.ToPng()!;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated <= samples.Length * 1.5, $"allocated {allocated} bytes for {samples.Length} bytes of samples");
        var decoded = ReadPng(png);
        Assert.Equal((w, h, 8, 2), (decoded.Width, decoded.Height, decoded.Depth, decoded.ColorType));
        for (var y = 0; y < h; y += 97)
        {
            Assert.Equal(samples.AsSpan(y * w * 3, w * 3).ToArray(), decoded.Rows[y]);
        }
    }

    [Fact]
    public void LargePredictedImageToPngAllocatesLittleMoreThanItsSamples()
    {
        const int w = 1200, h = 900;
        var samples = new byte[w * h * 3];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (byte)((i / 3 % w) + (i / (w * 3) * 3));
        }

        var predicted = TestPdf.Deflate(FilterTests.PngPredict(samples, w * 3, 3));
        var image = SingleImage($"/Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /DecodeParms << /Predictor 15 /Colors 3 /Columns {w} >>", predicted, deflate: false, filter: "/Filter /FlateDecode");
        _ = image.ToPng();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var png = image.ToPng()!;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated <= samples.Length * 1.5, $"allocated {allocated} bytes for {samples.Length} bytes of samples");
        var decoded = ReadPng(png);
        for (var y = 0; y < h; y += 89)
        {
            Assert.Equal(samples.AsSpan(y * w * 3, w * 3).ToArray(), decoded.Rows[y]);
        }
    }

    [Fact]
    public void ShortInvertedAndOddWidthSamples()
    {
        var gray = SingleImage("/Width 3 /Height 3 /ColorSpace /DeviceGray /BitsPerComponent 8 /Decode [1 0]", [0, 10, 20, 30], deflate: true);
        Assert.Equal(
            [[255, 245, 235], [225, 255, 255], [255, 255, 255]],
            ReadPng(gray.ToPng()!).Rows);

        var rgb4 = SingleImage("/Width 3 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 4", [0xF0, 0x0F, 0x00, 0xFF, 0x80], deflate: false);
        Assert.Equal(
            [[255, 0, 0, 255, 0, 0, 255, 255, 136], [0, 0, 0, 0, 0, 0, 0, 0, 0]],
            ReadPng(rgb4.ToPng()!).Rows);

        var cmyk = SingleImage("/Width 2 /Height 2 /ColorSpace /DeviceCMYK /BitsPerComponent 8", [0, 0, 0, 0, 255, 0, 0, 128, 0, 0, 255], deflate: true);
        Assert.Equal(
            [[255, 255, 255, 0, 127, 127], [255, 255, 0, 255, 255, 255]],
            ReadPng(cmyk.ToPng()!).Rows);
    }

    [Fact]
    public void OversizedImageIsRejectedBeforeDecoding()
    {
        var image = SingleImage("/Width 20000 /Height 20000 /ColorSpace /DeviceGray /BitsPerComponent 8", TestPdf.Deflate(new byte[4 * 1024 * 1024]), deflate: false, filter: "/Filter /FlateDecode");
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(image.ToPng());
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024 * 1024);
        Assert.Null(SingleImage("/Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 3", [0], deflate: false).ToPng());
    }

    private static PdfImage SingleImage(string dict, byte[] data, bool deflate, string filter = "")
    {
        var pdf = TestPdf.WithPages("q 10 0 0 10 0 0 cm /Im Do Q");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /XObject << /Im 30 0 R >> >> >>");
        pdf.AddStream(30, $"/Type /XObject /Subtype /Image {dict} {filter}", data, deflate);
        var doc = PdfDocument.Open(pdf.Build());
        return Assert.Single(doc.Pages[0].GetImages());
    }

    [Fact]
    public void PagesWithoutImages()
    {
        using var doc = PdfDocument.Open(TestPdf.WithPages("BT /F1 12 Tf (x) Tj ET /Missing Do").Build());
        Assert.Empty(doc.Pages[0].GetImages());
    }
}
