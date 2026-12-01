namespace Hypapdf.Tests;

public class FixtureTests
{
    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "testdata", name);

    [Fact]
    public void BasicDocument()
    {
        using var pdf = PdfDocument.Open(Path("basic.pdf"));
        Assert.Equal(2, pdf.PageCount);
        Assert.Equal("Hypapdf test document", pdf.Info.Title);
        Assert.Equal("Hypapdf contributors", pdf.Info.Author);
        Assert.Equal("Text extraction", pdf.Info.Subject);
        Assert.Equal("generate.py", pdf.Info.Creator);
        Assert.NotNull(pdf.Info.Producer);
        Assert.NotNull(pdf.Info.CreationDate);
        var text = pdf.Pages[0].ExtractText();
        Assert.Equal(
            "Hello, World! This is page one.\nBold heading\nmonospace text 12345\nAccents: café naïve über été € 5",
            text);
        Assert.Equal("Second page, line one.\nSecond page, line two.", pdf.Pages[1].ExtractText());
    }

    [Theory]
    [InlineData("encrypted-rc4-40.pdf")]
    [InlineData("encrypted-rc4-128.pdf")]
    [InlineData("encrypted-aes-128.pdf")]
    [InlineData("encrypted-aes-256.pdf")]
    [InlineData("encrypted-aes-256-r5.pdf")]
    public void DecryptsWithEmptyUserPassword(string file)
    {
        using var pdf = PdfDocument.Open(Path(file));
        Assert.True(pdf.IsEncrypted);
        Assert.Equal("Hypapdf test document", pdf.Info.Title);
        Assert.StartsWith("Hello, World! This is page one.", pdf.Pages[0].ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("encrypted-rc4-40-password.pdf")]
    [InlineData("encrypted-rc4-128-password.pdf")]
    [InlineData("encrypted-aes-128-password.pdf")]
    [InlineData("encrypted-aes-256-password.pdf")]
    [InlineData("encrypted-aes-256-r5-password.pdf")]
    public void PasswordsAreRequiredAndChecked(string file)
    {
        var missing = Assert.Throws<PdfEncryptedException>(() => PdfDocument.Open(Path(file)));
        Assert.Contains("needs a password", missing.Message, StringComparison.Ordinal);
        Assert.Throws<PdfEncryptedException>(() => PdfDocument.Open(Path(file), new PdfReadOptions { Password = "wrong" }));
        foreach (var password in new[] { "user-secret", "owner-secret" })
        {
            using var pdf = PdfDocument.Open(Path(file), new PdfReadOptions { Password = password });
            Assert.StartsWith("Hello, World!", pdf.ExtractText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RotatedPage()
    {
        using var pdf = PdfDocument.Open(Path("rotated.pdf"));
        Assert.Equal(90, pdf.Pages[0].Rotation);
        Assert.Equal("Rotated text upwards", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void ManyPagesInParallel()
    {
        using var pdf = PdfDocument.Open(Path("many-pages.pdf"));
        Assert.Equal(50, pdf.PageCount);
        var sequential = pdf.ExtractText();
        var parallel = pdf.ExtractText(new PdfTextOptions { MaxDegreeOfParallelism = 8 });
        Assert.Equal(sequential, parallel);
        Assert.Contains("Page 50 line 40: the quick brown fox jumps over the lazy dog.", parallel, StringComparison.Ordinal);
    }

    [Fact]
    public void FormXObjectHeader()
    {
        using var pdf = PdfDocument.Open(Path("form-xobject.pdf"));
        Assert.Equal("Header from a form XObject\nBody of page 2", pdf.Pages[1].ExtractText());
    }

    [Fact]
    public void EmbeddedTrueTypeSubset()
    {
        using var pdf = PdfDocument.Open(Path("truetype.pdf"));
        Assert.Equal("Grüße aus Köln – Ελληνικά – Кириллица\nLigature-free text: office fly", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void RewrittenByPypdf()
    {
        using var pdf = PdfDocument.Open(Path("compressed.pdf"));
        Assert.StartsWith("Hello, World!", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void XmpAndPermissions()
    {
        using var plain = PdfDocument.Open(Path("basic.pdf"));
        Assert.Equal(-1, plain.Permissions);
        Assert.Null(plain.XmpMetadata);
        using var encrypted = PdfDocument.Open(Path("encrypted-aes-128.pdf"));
        Assert.NotEqual(0, encrypted.Permissions);
    }
}
