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
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("5")]
    public void Type0FontWithoutADescendantFontStillReadsText(string descendants)
    {
        using var doc = Document("BT /X 12 Tf 72 720 Td <0041> Tj ET",
            $"<< /Type /Font /Subtype /Type0 /BaseFont /Broken /Encoding /Identity-H /DescendantFonts {descendants} >>");
        Assert.NotNull(doc.Pages[0].ExtractText());
        Assert.NotNull(doc.Pages[0].GetWords());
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

    [Theory]
    [InlineData("Japan1", 1200, "一")]
    [InlineData("Japan1", 843, "あ")]
    [InlineData("GB1", 4000, "姓")]
    [InlineData("CNS1", 1000, "汗")]
    [InlineData("Korea1", 1000, "ャ")]
    [InlineData("KR", 1000, "래")]
    public void CjkCollectionsWithoutToUnicode(string ordering, int cid, string expected)
    {
        using var doc = CidFont(ordering, "Identity-H", $"<{cid:X4}{cid + 1:X4}>");
        var text = doc.Pages[0].ExtractText();
        Assert.StartsWith(expected, text, StringComparison.Ordinal);
        Assert.Equal(2, doc.Pages[0].GetLetters().Count);
        Assert.Equal(CidToUnicode.ForOrdering(ordering)!.Lookup(cid + 1), doc.Pages[0].GetLetters()[1].Value);
    }

    [Fact]
    public void CjkCollectionSequencesAndSupplementaryCharacters()
    {
        using var japan = CidFont("Japan1", "Identity-H", "<1FFD>");
        Assert.Equal("sec", japan.Pages[0].ExtractText());
        using var cns = CidFont("CNS1", "Identity-H", "<3A32>");
        Assert.Equal("\U00021903", cns.Pages[0].ExtractText());
        using var selector = CidFont("Japan1", "Identity-H", "<00E6>");
        Assert.Equal("0", selector.Pages[0].ExtractText());
    }

    [Fact]
    public void CjkCollectionNeedsKnownCids()
    {
        using var jis = CidFont("Japan1", "H", "<24222424>");
        Assert.Equal("あい", jis.Pages[0].ExtractText());
        using var unknown = CidFont("Japan1", "Unknown-H", "<04B0>");
        Assert.Equal(string.Empty, unknown.Pages[0].ExtractText());
        using var other = CidFont("Identity", "Identity-H", "<04B0>");
        Assert.Equal(string.Empty, other.Pages[0].ExtractText());
        Assert.Null(CidToUnicode.ForOrdering("Japan2"));
        Assert.Null(CidToUnicode.ForOrdering("Japan1")!.Lookup(0));
        Assert.Null(CidToUnicode.ForOrdering("Japan1")!.Lookup(1 << 20));
    }

    [Fact]
    public void CjkCollectionTablesDecode()
    {
        Assert.Equal(23060, CidToUnicode.ForOrdering("Japan1")!.Count);
        Assert.Equal(30284, CidToUnicode.ForOrdering("GB1")!.Count);
        Assert.Equal(19179, CidToUnicode.ForOrdering("CNS1")!.Count);
        Assert.Equal(18352, CidToUnicode.ForOrdering("Korea1")!.Count);
        Assert.Equal(22897, CidToUnicode.ForOrdering("KR")!.Count);
        Assert.True(CidToUnicode.IsLoaded("KR"));
        Assert.False(CidToUnicode.IsLoaded("Identity"));
        Assert.False(CidToUnicode.IsCollection("Identity"));
        Assert.Equal(22897, CidToUnicode.Load("KR").Count);
        Assert.Throws<InvalidDataException>(() => CidToUnicode.Decode([]));
        Assert.Throws<InvalidDataException>(() => CidToUnicode.Decode([0]));
        Assert.Throws<InvalidDataException>(() => CidToUnicode.Decode([2, 0, 1]));
        Assert.Throws<InvalidDataException>(() => CidToUnicode.Decode([2, 5, 1, 0]));
        Assert.Throws<InvalidDataException>(() => CidToUnicode.Decode([0xFF, 0xFF, 0xFF, 0xFF, 0xFF]));
        Assert.Equal("AB", CidToUnicode.Decode([3, 1, 2, 130, 1]).Lookup(1) + CidToUnicode.Decode([3, 1, 2, 130, 1]).Lookup(2));
    }

    [Fact]
    public void CffCustomEncodingFormat0()
    {
        var program = Cff(charset: [0, 0x01, 0x87, 0x01, 0x88, 0x00, 0x22], encoding: [0x00, 3, 65, 66, 67], glyphs: 4, "eacute", "germandbls");
        Assert.Equal("éßA", Type1CText("(ABC)", program));
        Assert.Equal("éxA", Type1CText("(ABC)", program, "/Encoding << /Differences [66 /x] >>"));
        Assert.Equal("ABC", Type1CText("(ABC)", program, "/Encoding /WinAnsiEncoding"));
    }

    [Fact]
    public void CffCustomEncodingFormat1WithSupplements()
    {
        var program = Cff(charset: [1, 0x01, 0x87, 1, 0x00, 0x22, 0], encoding: [0x81, 1, 65, 2, 1, 68, 0x01, 0x88], glyphs: 4, "eacute", "germandbls");
        Assert.Equal("éßAß", Type1CText("(ABCD)", program));
        var format2 = Cff(charset: [2, 0x01, 0x87, 0, 1], encoding: [0x00, 2, 65, 66], glyphs: 3, "eacute", "germandbls");
        Assert.Equal("éß", Type1CText("(AB)", format2));
    }

    [Fact]
    public void CffPredefinedAndDamagedPrograms()
    {
        var expert = Cff(charset: [0], encoding: null, glyphs: 2, encodingOffset: 1);
        Assert.Same(Encodings.MacExpert, CffEncoding.Read(expert));
        Assert.Null(CffEncoding.Read(Cff(charset: [0], encoding: null, glyphs: 2, encodingOffset: 0)));
        Assert.Null(CffEncoding.Read(Cff(charset: [0], encoding: [0x00, 1, 65], glyphs: 2, charsetOffset: 1)));
        Assert.Null(CffEncoding.Read(Cff(charset: [0], encoding: [0x02, 1, 65], glyphs: 2)));
        Assert.Null(CffEncoding.Read(Cff(charset: [7], encoding: [0x00, 1, 65], glyphs: 2)));
        Assert.Null(CffEncoding.Read(Cff(charset: [0], encoding: [0x00, 1, 65], glyphs: 2, ros: true)));
        var valid = Cff(charset: [0, 0x01, 0x87], encoding: [0x00, 1, 65], glyphs: 2, "eacute");
        Assert.Equal("eacute", CffEncoding.Read(valid)![65]);
        for (var cut = 0; cut < valid.Length; cut++)
        {
            CffEncoding.Read(valid.AsSpan(0, cut));
        }

        Assert.Null(CffEncoding.Read([1, 0, 4, 1, 0, 0]));
        Assert.Null(CffEncoding.Read([2, 0, 4, 1]));
        Assert.Null(CffEncoding.Read("OTTO"u8.ToArray()));
        Assert.Equal("éA", Type1CText("(AB)", Cff(charset: [0, 0x01, 0x87, 0x00, 0x22], encoding: [0x00, 2, 65, 66], glyphs: 3, "eacute"), subtype: "OpenType", otf: true));
    }

    private static PdfDocument CidFont(string ordering, string encoding, string hex) =>
        Document($"BT /X 12 Tf 72 720 Td {hex} Tj ET",
            $"<< /Type /Font /Subtype /Type0 /BaseFont /CJK /Encoding /{encoding} /DescendantFonts [31 0 R] >>",
            (31, $"<< /Type /Font /Subtype /CIDFontType0 /BaseFont /CJK /CIDSystemInfo << /Registry (Adobe) /Ordering ({ordering}) /Supplement 0 >> >>"));

    private static string Type1CText(string text, byte[] program, string encoding = "", string subtype = "Type1C", bool otf = false)
    {
        if (otf)
        {
            program = OpenType(program);
        }

        var pdf = TestPdf.WithPages($"BT /X 12 Tf 72 720 Td {text} Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /X 30 0 R >> >> >>");
        pdf.Add(30, $"<< /Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Custom /FontDescriptor 31 0 R {encoding} >>");
        pdf.Add(31, "<< /Type /FontDescriptor /FontName /Custom /Flags 4 /FontFile3 32 0 R >>");
        pdf.AddStream(32, $"/Subtype /{subtype}", program, deflate: true);
        using var doc = PdfDocument.Open(pdf.Build());
        return doc.Pages[0].ExtractText();
    }

    /// <summary>A minimal CFF font: one name, a Top DICT with charset, Encoding and CharStrings offsets, and the given strings.</summary>
    private static byte[] Cff(byte[] charset, byte[]? encoding, int glyphs, params string[] strings) =>
        Cff(charset, encoding, glyphs, -1, -1, false, strings);

    private static byte[] Cff(byte[] charset, byte[]? encoding, int glyphs, int encodingOffset = -1, int charsetOffset = -1, bool ros = false, params string[] strings)
    {
        static byte[] Index(IReadOnlyList<byte[]> items)
        {
            if (items.Count == 0)
            {
                return [0, 0];
            }

            var bytes = new List<byte> { (byte)(items.Count >> 8), (byte)items.Count, 1 };
            var offset = 1;
            bytes.Add((byte)offset);
            foreach (var item in items)
            {
                offset += item.Length;
                bytes.Add((byte)offset);
            }

            foreach (var item in items)
            {
                bytes.AddRange(item);
            }

            return [.. bytes];
        }

        static byte[] Int(int v) => [29, (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

        var header = new byte[] { 1, 0, 4, 1 };
        var name = Index([TestPdf.Ascii("Test")]);
        var stringIndex = Index(strings.Select(TestPdf.Ascii).ToArray());
        var globalSubrs = Index([]);
        var charStrings = Index(Enumerable.Range(0, glyphs).Select(_ => new byte[] { 14 }).ToArray());
        var dictLength = (ros ? 5 : 0) + 18 + 11;
        var topLength = 2 + 1 + 2 + dictLength;
        var start = header.Length + name.Length + topLength + stringIndex.Length + globalSubrs.Length;
        var charsetAt = start;
        var encodingAt = charsetAt + charset.Length;
        var charStringsAt = encodingAt + (encoding?.Length ?? 0);
        var dict = new List<byte>();
        if (ros)
        {
            dict.AddRange([139, 139, 139, 12, 30]);
        }

        dict.AddRange([.. Int(charsetOffset >= 0 ? charsetOffset : charsetAt), 15]);
        dict.AddRange([.. Int(encodingOffset >= 0 ? encodingOffset : encodingAt), 16]);
        dict.AddRange([.. Int(charStringsAt), 17]);
        dict.AddRange([247, 0, 18, 28, 0, 1, 30, 0x1F, 251, 0, 19]);
        var top = Index([[.. dict]]);
        return [.. header, .. name, .. top, .. stringIndex, .. globalSubrs, .. charset, .. encoding ?? [], .. charStrings];
    }

    private static byte[] OpenType(byte[] cff)
    {
        var head = new byte[12 + 16];
        "OTTO"u8.CopyTo(head);
        head[5] = 1;
        "CFF "u8.CopyTo(head.AsSpan(12));
        head[12 + 11] = (byte)head.Length;
        head[12 + 14] = (byte)(cff.Length >> 8);
        head[12 + 15] = (byte)cff.Length;
        return [.. head, .. cff];
    }
}
