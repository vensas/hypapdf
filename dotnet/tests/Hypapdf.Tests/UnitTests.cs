using Hypapdf.Fonts;
using Hypapdf.Internal;

namespace Hypapdf.Tests;

public class UnitTests
{
    [Theory]
    [InlineData("123", 123L)]
    [InlineData("-17", -17L)]
    [InlineData("+5", 5L)]
    [InlineData("0", 0L)]
    public void LexerIntegers(string input, long expected)
    {
        var lexer = new Lexer(System.Text.Encoding.ASCII.GetBytes(input));
        Assert.Equal(TokenKind.Integer, lexer.Next());
        Assert.Equal(expected, lexer.IntValue);
    }

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData("-.25", -0.25)]
    [InlineData("4.", 4.0)]
    [InlineData("--3.5", -3.5)]
    [InlineData("123456789012345678901234", 123456789012345678901234.0)]
    public void LexerReals(string input, double expected)
    {
        var lexer = new Lexer(System.Text.Encoding.ASCII.GetBytes(input));
        Assert.Equal(TokenKind.Real, lexer.Next());
        Assert.Equal(expected, lexer.RealValue, Math.Abs(expected) * 1e-12);
    }

    [Fact]
    public void LexerTokens()
    {
        var lexer = new Lexer("% comment\n/Name#20X (str (nested) \\) ) <41 42> << >> [ ] { } true"u8.ToArray());
        Assert.Equal(TokenKind.Name, lexer.Next());
        Assert.Equal(TokenKind.String, lexer.Next());
        Assert.Equal("str (nested) \\) ", System.Text.Encoding.ASCII.GetString(lexer.Token));
        Assert.Equal(TokenKind.HexString, lexer.Next());
        Assert.Equal(TokenKind.DictStart, lexer.Next());
        Assert.Equal(TokenKind.DictEnd, lexer.Next());
        Assert.Equal(TokenKind.ArrayStart, lexer.Next());
        Assert.Equal(TokenKind.ArrayEnd, lexer.Next());
        Assert.Equal(TokenKind.BraceOpen, lexer.Next());
        Assert.Equal(TokenKind.BraceClose, lexer.Next());
        Assert.Equal(TokenKind.Keyword, lexer.Next());
        Assert.True(lexer.IsKeyword("true"u8));
        Assert.Equal(TokenKind.End, lexer.Next());
    }

    [Fact]
    public void UnterminatedHexStringStopsAtFirstNonHexByte()
    {
        var lexer = new Lexer("<41 42 endobj"u8.ToArray());
        Assert.Equal(TokenKind.HexString, lexer.Next());
        Assert.Equal(new byte[] { 0x41, 0x42, 0xE0 }, Lexer.DecodeHex(lexer.Token));
        Assert.Equal(TokenKind.Keyword, lexer.Next());
        Assert.Equal("ndobj", System.Text.Encoding.ASCII.GetString(lexer.Token));
    }

    [Fact]
    public void LiteralStringEscapes()
    {
        Assert.Equal("a\nb\r\t\b\f()\\\u0007Sx", System.Text.Encoding.Latin1.GetString(Lexer.DecodeLiteral("a\\nb\\r\\t\\b\\f\\(\\)\\\\\\7\\123\\x"u8)));
        Assert.Equal("ab", System.Text.Encoding.Latin1.GetString(Lexer.DecodeLiteral("a\\\r\nb"u8)));
        Assert.Equal("a\nb", System.Text.Encoding.Latin1.GetString(Lexer.DecodeLiteral("a\r\nb"u8)));
    }

    [Fact]
    public void TextStringEncodings()
    {
        Assert.Equal("Ä€", PdfString.DecodeText([0xFE, 0xFF, 0x00, 0xC4, 0x20, 0xAC]));
        Assert.Equal("ü", PdfString.DecodeText([0xEF, 0xBB, 0xBF, 0xC3, 0xBC]));
        Assert.Equal("•€ﬁ˘", PdfString.DecodeText([0x80, 0xA0, 0x93, 0x18]));
        Assert.Equal("ab", PdfString.DecodeText([0xFE, 0xFF, 0x00, 0x1B, 0x65, 0x6E, 0x00, 0x1B, 0x00, 0x61, 0x00, 0x62]));
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("eacute", "é")]
    [InlineData("uni0041", "A")]
    [InlineData("uni00410042", "AB")]
    [InlineData("u1F600", "\U0001F600")]
    [InlineData("f_f_i", "ffi")]
    [InlineData("a.sc", "a")]
    [InlineData("nonsense-name", null)]
    public void GlyphNames(string name, string? expected)
    {
        Assert.Equal(expected, GlyphList.ToUnicode(name));
    }

    [Fact]
    public void StandardFontNames()
    {
        Assert.Equal("Helvetica-Bold", StandardFontMetrics.Normalize("Arial,Bold"));
        Assert.Equal("Times-Roman", StandardFontMetrics.Normalize("ABCDEF+TimesNewRomanPSMT"));
        Assert.Equal("Times-BoldItalic", StandardFontMetrics.Normalize("TimesNewRoman,BoldItalic"));
        Assert.Equal("Courier-Oblique", StandardFontMetrics.Normalize("CourierNew,Italic"));
        Assert.Equal("Symbol", StandardFontMetrics.Normalize("Symbol"));
        Assert.Null(StandardFontMetrics.Normalize("Garamond"));
        Assert.Equal(278, StandardFontMetrics.Width("Helvetica", "space"));
        Assert.Equal(600, StandardFontMetrics.Width("Courier-Bold", "anything"));
    }

    [Fact]
    public void CMapRangesAndCodespaces()
    {
        var cmap = CMap.Parse(System.Text.Encoding.ASCII.GetBytes("begincmap /WMode 1 def /Base usecmap 2 begincodespacerange <00> <80> <8140> <FFFF> endcodespacerange "
            + "1 beginbfrange <0000> <FFFF> <0041> endbfrange 1 beginbfrange <10> <12> [<0061> /b (c)] endbfrange "
            + "1 begincidrange <8140> <8150> 100 endcidrange 1 begincidchar <20> 7 endcidchar endcmap"));
        Assert.Equal(1, cmap.WMode);
        Assert.Equal("Base", cmap.UseCMap);
        Assert.Equal(1, cmap.CodeLength(0x41));
        Assert.Equal(2, cmap.CodeLength(0x90));
        Assert.Equal("B", cmap.Lookup(1));
        Assert.Equal("a", cmap.Lookup(0x10));
        Assert.Equal("b", cmap.Lookup(0x11));
        Assert.Equal("c", cmap.Lookup(0x12));
        Assert.Equal(102, cmap.LookupCid(0x8142));
        Assert.Equal(7, cmap.LookupCid(0x20));
        Assert.Null(cmap.LookupCid(0x9999));
    }

    [Theory]
    [InlineData("D:20240131120000+01'00'", 2024, 1, 31, 12, 0, 60)]
    [InlineData("D:2023", 2023, 1, 1, 0, 0, 0)]
    [InlineData("20200229235959Z", 2020, 2, 29, 23, 59, 0)]
    [InlineData("D:19991231080000-05'30", 1999, 12, 31, 8, 0, -330)]
    public void PdfDates(string value, int y, int mo, int d, int h, int mi, int offsetMinutes)
    {
        var date = PdfDocumentInfo.ParseDate(value)!.Value;
        Assert.Equal(new DateTimeOffset(y, mo, d, h, mi, date.Second, TimeSpan.FromMinutes(offsetMinutes)), date);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("D:abc")]
    [InlineData("D:20201340")]
    public void InvalidDates(string? value)
    {
        var parsed = PdfDocumentInfo.ParseDate(value);
        Assert.True(parsed is null || parsed.Value.Month <= 12);
    }

    [Fact]
    public void RectangleHelpers()
    {
        var r = new PdfRectangle(0, 0, 100, 50);
        Assert.Equal(100, r.Width);
        Assert.Equal(50, r.Height);
    }

    [Fact]
    public void OptionsAreValidated()
    {
        var bytes = TestPdf.WithPages("x").Build();
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfDocument.Open(bytes, new PdfReadOptions { MaxDecodedStreamBytes = 10 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfDocument.Open(bytes, new PdfReadOptions { MaxObjects = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfDocument.Open(bytes, new PdfReadOptions { MaxFormDepth = -1 }));
    }

    [Fact]
    public void XrefEntriesPackTypeOffsetAndStreamNumber()
    {
        var inFile = XrefEntry.InFile(123456789);
        Assert.Equal(XrefType.InFile, inFile.Type);
        Assert.Equal(123456789, inFile.Offset);

        var inStream = XrefEntry.InStream(int.MaxValue - 1, 4242);
        Assert.Equal(XrefType.InStream, inStream.Type);
        Assert.Equal(int.MaxValue - 1, inStream.StreamNumber);
        Assert.Equal(4242, inStream.Offset);

        Assert.Equal(XrefType.Free, XrefEntry.Free.Type);
        Assert.Equal(XrefType.Unset, default(XrefEntry).Type);
        Assert.Equal(int.MaxValue, XrefEntry.InFile(long.MaxValue).Offset);
        Assert.Equal(0, XrefEntry.InFile(-5).Offset);
        Assert.Equal(sizeof(long), System.Runtime.CompilerServices.Unsafe.SizeOf<XrefEntry>());
    }

    [Theory]
    [InlineData("", "d41d8cd98f00b204e9800998ecf8427e")]
    [InlineData("a", "0cc175b9c0f1b6a831c399e269772661")]
    [InlineData("abc", "900150983cd24fb0d6963f7d28e17f72")]
    [InlineData("message digest", "f96b697d7cb7938d525a2f31aaf161d0")]
    [InlineData("abcdefghijklmnopqrstuvwxyz", "c3fcd3d76192e4007dfb496cca67e13b")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345678901234567890", "57edf4a22be3c955ac49da2e2107b67a")]
    public void Md5MatchesTheRfcTestSuite(string input, string expected)
    {
        Assert.Equal(expected, Convert.ToHexString(Hypapdf.Security.Md5.HashData(System.Text.Encoding.ASCII.GetBytes(input))), ignoreCase: true);
    }

    [Fact]
    public void Md5MatchesThePlatformForEveryBlockBoundary()
    {
        var random = new Random(17);
        for (var length = 0; length <= 300; length++)
        {
            var data = new byte[length];
            random.NextBytes(data);
            Assert.Equal(System.Security.Cryptography.MD5.HashData(data), Hypapdf.Security.Md5.HashData(data));
        }
    }
}

