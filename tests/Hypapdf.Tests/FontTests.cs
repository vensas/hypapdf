using Hypapdf.Fonts;

namespace Hypapdf.Tests;

public class FontTests
{
    private static PdfDocument Document(string content, string fontDict, params (int Number, string Body)[] extra)
    {
        var pdf = TestPdf.WithPages(content);
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /X 30 0 R >> >> >>");
        pdf.Add(30, fontDict);
        foreach (var (number, body) in extra)
        {
            pdf.Add(number, body);
        }

        return PdfDocument.Open(pdf.Build());
    }

    private static byte[] Font(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "testdata", name));

    [Fact]
    public void TrueTypeCmapIsInverted()
    {
        foreach (var file in new[] { "dejavu-subset.ttf", "dejavu-subset-post.ttf" })
        {
            var map = TrueTypeCmap.GlyphToUnicode(Font(file));
            Assert.NotNull(map);
            Assert.Contains("G", map!.Values);
            Assert.Contains("ü", map.Values);
            Assert.Contains("ß", map.Values);
        }

        Assert.Null(TrueTypeCmap.GlyphToUnicode([1, 2, 3]));
        Assert.Null(TrueTypeCmap.GlyphToUnicode(new byte[64]));
    }

    [Fact]
    public void IdentityFontWithoutToUnicodeUsesEmbeddedCmap()
    {
        var program = Font("dejavu-subset.ttf");
        var map = TrueTypeCmap.GlyphToUnicode(program)!;
        var gid = map.First(e => e.Value == "K").Key;
        var pdf = TestPdf.WithPages($"BT /X 12 Tf 72 720 Td <{gid:X4}> Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /X 30 0 R >> >> >>");
        pdf.Add(30, "<< /Type /Font /Subtype /Type0 /BaseFont /DejaVu /Encoding /Identity-H /DescendantFonts [31 0 R] >>");
        pdf.Add(31, "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /DejaVu /CIDToGIDMap /Identity /FontDescriptor 32 0 R /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> >>");
        pdf.Add(32, "<< /Type /FontDescriptor /FontName /DejaVu /Flags 32 /FontFile2 33 0 R >>");
        pdf.AddStream(33, "", program, deflate: true);
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("K", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void CjkCollectionAsciiRange()
    {
        using var doc = Document("BT /X 12 Tf 72 720 Td <00350049> Tj ET",
            "<< /Type /Font /Subtype /Type0 /BaseFont /Mincho /Encoding /Identity-H /DescendantFonts [31 0 R] >>",
            (31, "<< /Type /Font /Subtype /CIDFontType0 /BaseFont /Mincho /CIDSystemInfo << /Registry (Adobe) /Ordering (Japan1) /Supplement 6 >> >>"));
        Assert.Equal("Th", doc.Pages[0].ExtractText());
    }

    [Theory]
    [InlineData("UniJIS-UCS2-H", "<65E5672C>", "日本")]
    [InlineData("90ms-RKSJ-H", "<93FA967B41>", "日本A")]
    [InlineData("GBK-EUC-H", "<D6D0CEC4>", "中文")]
    [InlineData("KSC-EUC-H", "<C7D1B1DB>", "한글")]
    [InlineData("ETen-B5-H", "<A4A4A4E5>", "中文")]
    public void PredefinedCjkEncodings(string encoding, string hex, string expected)
    {
        using var doc = Document($"BT /X 12 Tf 72 720 Td {hex} Tj ET",
            $"<< /Type /Font /Subtype /Type0 /BaseFont /CJK /Encoding /{encoding} /DescendantFonts [31 0 R] >>",
            (31, "<< /Type /Font /Subtype /CIDFontType0 /BaseFont /CJK /DW 1000 >>"));
        Assert.Equal(expected, doc.Pages[0].ExtractText());
    }

    [Fact]
    public void EmbeddedEncodingCMapAndVerticalWriting()
    {
        var cmap = "/CIDInit /ProcSet findresource begin begincmap /WMode 1 def 1 begincodespacerange <00> <FF> endcodespacerange "
            + "1 begincidrange <41> <5A> 1 endcidrange endcmap";
        var pdf = TestPdf.WithPages("BT /X 10 Tf 100 700 Td (AB) Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /X 30 0 R >> >> >>");
        pdf.Add(30, "<< /Type /Font /Subtype /Type0 /BaseFont /V /Encoding 32 0 R /DescendantFonts [31 0 R] /ToUnicode 33 0 R >>");
        pdf.Add(31, "<< /Type /Font /Subtype /CIDFontType0 /BaseFont /V /W [1 2 500] >>");
        pdf.AddStream(32, "/Type /CMap /CMapName /Custom-V", TestPdf.Ascii(cmap));
        pdf.AddStream(33, "", TestPdf.Ascii("1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfrange <41> <42> <0058> endbfrange"));
        using var doc = PdfDocument.Open(pdf.Build());
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal("X", letters[0].Value);
        Assert.Equal("Y", letters[1].Value);
        Assert.Equal(700, letters[0].Y, 3);
        Assert.Equal(690, letters[1].Y, 3);
        Assert.Equal(100, letters[1].X, 3);
        Assert.Equal("XY", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void Type3FontsUseFontMatrixAndBoundingBox()
    {
        using var doc = Document("BT /X 10 Tf 72 720 Td (ab) Tj ET",
            "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 100 100] /FontMatrix [0.01 0 0 0.01 0 0] /FirstChar 97 /LastChar 98 /Widths [50 60] "
            + "/Encoding << /Type /Encoding /Differences [97 /a /b] >> /CharProcs << >> >>");
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal("a", letters[0].Value);
        Assert.Equal(5, letters[0].Width, 3);
        Assert.Equal(10, letters[0].FontSize, 3);
        Assert.Equal("ab", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void Type1BuiltInEncodingFromFontProgram()
    {
        var program = "%!PS-AdobeFont-1.0: Custom\n/Encoding 256 array\n0 1 255 {1 index exch /.notdef put} for\ndup 65 /eacute put\ndup 66 /germandbls put\nreadonly def\ncurrentfile eexec\n";
        var pdf = TestPdf.WithPages("BT /X 12 Tf 72 720 Td (AB) Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /X 30 0 R >> >> >>");
        pdf.Add(30, "<< /Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Custom /FontDescriptor 31 0 R /FirstChar 65 /LastChar 66 /Widths [500 500] >>");
        pdf.Add(31, "<< /Type /FontDescriptor /FontName /Custom /Flags 4 /FontFile 32 0 R >>");
        pdf.AddStream(32, $"/Length1 {program.Length} /Length2 0 /Length3 0", TestPdf.Ascii(program));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("éß", doc.Pages[0].ExtractText());
        Assert.Equal("Custom", doc.Pages[0].GetLetters()[0].FontName);
    }

    [Fact]
    public void SymbolAndDingbatsFonts()
    {
        using var symbol = Document("BT /X 12 Tf 72 720 Td (abg) Tj ET", "<< /Type /Font /Subtype /Type1 /BaseFont /Symbol >>");
        Assert.Equal("αβγ", symbol.Pages[0].ExtractText());
        using var dingbats = Document("BT /X 12 Tf 72 720 Td (4) Tj ET", "<< /Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats >>");
        Assert.Equal("✔", dingbats.Pages[0].ExtractText());
    }

    [Fact]
    public void IdentityToUnicodeNameAndMissingWidths()
    {
        using var doc = Document("BT /X 12 Tf 72 720 Td <00480069> Tj ET",
            "<< /Type /Font /Subtype /Type0 /BaseFont /U /Encoding /Identity-H /ToUnicode /Identity-H /DescendantFonts [31 0 R] >>",
            (31, "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /U /W [72 [600] 70000 70001 300] >>"));
        Assert.Equal("Hi", doc.Pages[0].ExtractText());
        Assert.Equal(12, doc.Pages[0].GetLetters()[1].Width, 3);
    }

    [Fact]
    public void WordSpacingAppliesToSingleByteSpaces()
    {
        using var doc = Document("BT /X 10 Tf 5 Tw 72 720 Td (a b) Tj ET", "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal(6 + 5, letters[1].Width, 3);
        Assert.Equal(6, letters[0].Width, 3);
    }

    [Fact]
    public void HorizontalScalingAndRise()
    {
        using var doc = Document("BT /X 10 Tf 50 Tz 3 Ts 72 720 Td (ab) Tj ET", "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal(3, letters[0].Width, 3);
        Assert.Equal(723, letters[0].Y, 3);
    }
}
