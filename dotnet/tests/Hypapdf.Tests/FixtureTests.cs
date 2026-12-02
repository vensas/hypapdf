namespace Hypapdf.Tests;

public class FixtureTests
{
    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "testdata", name);

    [Fact]
    public async Task BasicDocument()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("basic.pdf"));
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

    [Fact]
    public async Task TaggedDocumentIsReadInStructureOrder()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("tagged.pdf"));
        Assert.True(pdf.IsTagged);
        var page = pdf.Pages[0];
        Assert.Equal(
            "Tagged heading\n\nFirst paragraph with a span.\n\nSecond paragraph, drawn first.\n\nMonday\n\n23\n\nTuesday\n\n28\n\nText inside a form",
            page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder, IncludeArtifacts = false }));
        Assert.StartsWith("Running header\n\nTagged heading", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder }), StringComparison.Ordinal);
        Assert.EndsWith("Text inside a form\n\nPage 1", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder }), StringComparison.Ordinal);
        Assert.Contains("Monday\nTuesday", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder, UseStructureTree = false }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("encrypted-rc4-40.pdf")]
    [InlineData("encrypted-rc4-128.pdf")]
    [InlineData("encrypted-aes-128.pdf")]
    [InlineData("encrypted-aes-256.pdf")]
    [InlineData("encrypted-aes-256-r5.pdf")]
    public async Task DecryptsWithEmptyUserPassword(string file)
    {
        using var pdf = await PdfDocument.OpenAsync(Path(file));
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
    public async Task PasswordsAreRequiredAndChecked(string file)
    {
        var missing = await Assert.ThrowsAsync<PdfEncryptedException>(() => PdfDocument.OpenAsync(Path(file)));
        Assert.Contains("needs a password", missing.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<PdfEncryptedException>(() => PdfDocument.OpenAsync(Path(file), new PdfReadOptions { Password = "wrong" }));
        foreach (var password in new[] { "user-secret", "owner-secret" })
        {
            using var pdf = await PdfDocument.OpenAsync(Path(file), new PdfReadOptions { Password = password });
            Assert.StartsWith("Hello, World!", pdf.ExtractText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AesStreamsWithBadPaddingAreReadWithoutPadding()
    {
        var bytes = await File.ReadAllBytesAsync(Path("encrypted-attachments.pdf"));
        using (var pdf = PdfDocument.Open(bytes))
        {
            var content = (PdfStream)pdf.Resolve(pdf.Pages[0].Dictionary.GetRaw("Contents")!);
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(content.GetRawData(), out var segment));
            bytes = (byte[])bytes.Clone();
            bytes[segment.Offset + segment.Count - 1] ^= 0x55;
        }

        using var damaged = PdfDocument.Open(bytes);
        var stream = (PdfStream)damaged.Resolve(damaged.Pages[0].Dictionary.GetRaw("Contents")!);
        Assert.Equal("FlateDecode", stream.Dictionary.GetName("Filter"));
        _ = stream.GetData();
        _ = damaged.Pages[0].ExtractText();
    }

    [Fact]
    public async Task RotatedPage()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("rotated.pdf"));
        Assert.Equal(90, pdf.Pages[0].Rotation);
        Assert.Equal("Rotated text upwards", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public async Task ManyPagesInParallel()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("many-pages.pdf"));
        Assert.Equal(50, pdf.PageCount);
        var sequential = pdf.ExtractText();
        var parallel = pdf.ExtractText(new PdfTextOptions { MaxDegreeOfParallelism = 8 });
        Assert.Equal(sequential, parallel);
        Assert.Contains("Page 50 line 40: the quick brown fox jumps over the lazy dog.", parallel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FormXObjectHeader()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("form-xobject.pdf"));
        Assert.Equal("Header from a form XObject\nBody of page 2", pdf.Pages[1].ExtractText());
    }

    [Fact]
    public async Task EmbeddedTrueTypeSubset()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("truetype.pdf"));
        Assert.Equal("Grüße aus Köln – Ελληνικά – Кириллица\nLigature-free text: office fly", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public async Task RewrittenByPypdf()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("compressed.pdf"));
        Assert.StartsWith("Hello, World!", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task XmpAndPermissions()
    {
        using var plain = await PdfDocument.OpenAsync(Path("basic.pdf"));
        Assert.Equal(-1, plain.Permissions);
        Assert.Null(plain.XmpMetadata);
        using var encrypted = await PdfDocument.OpenAsync(Path("encrypted-aes-128.pdf"));
        Assert.NotEqual(0, encrypted.Permissions);
    }
}
