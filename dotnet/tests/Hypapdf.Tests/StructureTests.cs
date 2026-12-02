using System.Text;

namespace Hypapdf.Tests;

public class StructureTests
{
    [Fact]
    public void ReadsClassicCrossReferenceTable()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Hello) Tj ET").Build();
        using var pdf = PdfDocument.Open(bytes);
        Assert.Equal(1, pdf.PageCount);
        Assert.Equal("1.7", pdf.Version);
        Assert.False(pdf.WasRepaired);
        Assert.False(pdf.IsEncrypted);
        Assert.Equal("Hello", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void ReadsCrossReferenceStreamWithObjectStreams()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (In object streams) Tj ET", "BT /F1 12 Tf 72 720 Td (Page two) Tj ET")
            .Compress(1, 2, 3, 10, 12)
            .BuildWithXrefStream();
        using var pdf = PdfDocument.Open(bytes);
        Assert.False(pdf.WasRepaired);
        Assert.Equal(2, pdf.PageCount);
        Assert.Equal("In object streams\fPage two", pdf.ExtractText());
        Assert.IsType<PdfDictionary>(pdf.GetObject(3));
    }

    [Fact]
    public void IncrementalUpdateReplacesObjects()
    {
        var original = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Old text) Tj ET").Build();
        var updated = TestPdf.Update(original, new Dictionary<int, string>
        {
            [11] = "<< /Length 38 >>\nstream\nBT /F1 12 Tf 72 720 Td (New text) Tj ET\nendstream",
            [20] = "<< /Title (Updated) >>",
        });
        using var pdf = PdfDocument.Open(updated);
        Assert.Equal("New text", pdf.Pages[0].ExtractText());
        Assert.False(pdf.WasRepaired);
    }

    [Fact]
    public void RepairsWrongOffsets()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Shifted) Tj ET").Build();
        var text = Encoding.Latin1.GetString(bytes);
        var broken = Encoding.Latin1.GetBytes(text.Replace("\n1 0 obj", "\n\n\n\n1 0 obj", StringComparison.Ordinal));
        using var pdf = PdfDocument.Open(broken);
        Assert.Equal("Shifted", pdf.Pages[0].ExtractText());
        Assert.True(pdf.WasRepaired);
    }

    [Fact]
    public void RepairsMissingCrossReferenceTable()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (No xref) Tj ET").Build();
        var text = Encoding.Latin1.GetString(bytes);
        var cut = text[..text.LastIndexOf("\nxref", StringComparison.Ordinal)] + "trailer\n<< /Root 1 0 R >>\n%%EOF";
        using var pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(cut));
        Assert.True(pdf.WasRepaired);
        Assert.Equal("No xref", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void RepairsWithoutTrailerByFindingCatalog()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Catalog scan) Tj ET").Build();
        var text = Encoding.Latin1.GetString(bytes);
        var cut = text[..text.LastIndexOf("\nxref", StringComparison.Ordinal)];
        using var pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(cut));
        Assert.Equal("Catalog scan", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void ToleratesJunkBeforeHeader()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Junk first) Tj ET").Build();
        byte[] junk = [.. TestPdf.Ascii("garbage\n"), .. bytes];
        using var pdf = PdfDocument.Open(junk);
        Assert.Equal("Junk first", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void WrongStreamLengthIsRecovered()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(11, "<< /Length 999 >>\nstream\nBT /F1 12 Tf 72 720 Td (Bad length) Tj ET\nendstream");
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("Bad length", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void IndirectLengthIsResolved()
    {
        var pdf = TestPdf.WithPages("x");
        var content = "BT /F1 12 Tf 72 720 Td (Indirect) Tj ET";
        pdf.Add(11, $"<< /Length 30 0 R >>\nstream\n{content}\nendstream");
        pdf.Add(30, content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("Indirect", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void InheritsPageAttributes()
    {
        var pdf = TestPdf.WithPages("x", "y");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R 12 0 R] /Count 2 /MediaBox [0 0 595 842] /Rotate 90 /Resources << >> >>");
        pdf.Add(12, "<< /Type /Page /Parent 2 0 R /Contents 13 0 R /Rotate -90 /CropBox [10 10 500 800] >>");
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal(new PdfRectangle(0, 0, 595, 842), doc.Pages[0].MediaBox);
        Assert.Equal(90, doc.Pages[0].Rotation);
        Assert.Equal(842, doc.Pages[0].Width);
        Assert.Equal(270, doc.Pages[1].Rotation);
        Assert.Equal(new PdfRectangle(10, 10, 500, 800), doc.Pages[1].CropBox);
        Assert.Equal(2, doc.Pages[1].Number);
    }

    [Fact]
    public void PageTreeCyclesAreIgnored()
    {
        var pdf = TestPdf.WithPages("BT /F1 12 Tf (A) Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R 2 0 R] /Count 2 /Resources << /Font << /F1 3 0 R >> >> >>");
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal(1, doc.PageCount);
        Assert.Equal(PdfRectangle.Letter, doc.Pages[0].MediaBox);
    }

    [Fact]
    public void ObjectModelIsAccessible()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(40, "<< /Int 42 /Real -1.5 /Str (a\\(b\\)c) /Hex <48656C6C6F> /Name /A#20B /Arr [1 2.5 /N (s) true false null] /Ref 3 0 R /Nested << /K [ << /Deep 1 >> ] >> >>");
        using var doc = PdfDocument.Open(pdf.Build());
        var dict = Assert.IsType<PdfDictionary>(doc.GetObject(40));
        Assert.Equal(42, dict.GetInteger("Int"));
        Assert.Equal(-1.5, dict.GetNumber("Real"));
        Assert.Equal("a(b)c", dict.GetText("Str"));
        Assert.Equal("Hello", dict.GetText("Hex"));
        Assert.True(((PdfString)dict.Get("Hex")!).IsHex);
        Assert.Equal("A B", dict.GetName("Name"));
        var array = dict.GetArray("Arr")!;
        Assert.Equal(7, array.Count);
        Assert.Equal(2.5, array.GetNumber(1));
        Assert.Equal(PdfBoolean.True, array[4]);
        Assert.Equal(PdfObjectKind.Null, array[6].Kind);
        Assert.Same(PdfNull.Instance, array.Get(7));
        Assert.Same(PdfNull.Instance, array.Get(-1));
        Assert.Throws<IndexOutOfRangeException>(() => array[7]);
        Assert.IsType<PdfReference>(dict.GetRaw("Ref"));
        Assert.Equal("Helvetica", dict.GetDictionary("Ref")!.GetName("BaseFont"));
        Assert.Equal(1, dict.GetDictionary("Nested")!.GetArray("K")!.Get(0) is PdfDictionary d ? d.GetInteger("Deep") : 0);
        Assert.Null(dict.Get("Missing"));
        Assert.Null(doc.GetObject(9999));
        Assert.Contains("/Int 42", dict.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsNonPdfInput()
    {
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(Encoding.ASCII.GetBytes("Hello, this is not a PDF at all.")));
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open([0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0]));
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Page >> endobj\n%%EOF")));
    }

    [Fact]
    public void DeepNestingIsRejectedNotOverflowed()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(40, new string('[', 100_000) + new string(']', 100_000));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Null(doc.GetObject(40));
    }

    [Fact]
    public void OpensFromStreamAndMemory()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf (S) Tj ET").Build();
        using (var fromStream = PdfDocument.Open(new MemoryStream(bytes)))
        {
            Assert.Equal("S", fromStream.ExtractText());
        }

        using var fromMemory = PdfDocument.Open(new ReadOnlyMemory<byte>(bytes));
        Assert.Equal(1, fromMemory.PageCount);
    }

    [Fact]
    public async Task OpensAsync()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf (Async) Tj ET").Build();
        using var pdf = await PdfDocument.OpenAsync(new MemoryStream(bytes));
        Assert.Equal("Async", pdf.ExtractText());
    }

    [Fact]
    public void ResolveFollowsReferences()
    {
        var pdf = TestPdf.WithPages("x");
        using var doc = PdfDocument.Open(pdf.Build());
        var raw = doc.Catalog.GetRaw("Pages")!;
        Assert.IsType<PdfDictionary>(doc.Resolve(raw));
        Assert.Same(PdfInteger.Get(5), doc.Resolve(PdfInteger.Get(5)));
    }

    [Fact]
    public void ReadsTableRowsThatAreNotInTheStandardForm()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Loose rows) Tj ET").Build();
        var text = Encoding.Latin1.GetString(bytes);
        var loose = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^(\d{10}) (\d{5}) ([nf]) $",
            m => $"{long.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)}  {int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)} {m.Groups[3].Value}");
        Assert.NotEqual(text, loose);
        loose = FixStartXref(loose);
        using var pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(loose));
        Assert.False(pdf.WasRepaired);
        Assert.Equal("Loose rows", pdf.Pages[0].ExtractText());
    }

    [Fact]
    public void HybridFilePrefersTheCrossReferenceStreamOverFreeTableRows()
    {
        var stream = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Hybrid) Tj ET").Compress(1, 2, 3).BuildWithXrefStream();
        var text = Encoding.Latin1.GetString(stream);
        var startxref = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var xrefStream = long.Parse(text[(startxref + 9)..].Trim().Split('\n')[0], System.Globalization.CultureInfo.InvariantCulture);
        var body = text[..startxref];
        var table = body.Length;
        var hybrid = body +
            "xref\n0 4\n0000000000 65535 f \n0000000000 00000 f \n0000000000 00000 f \n0000000000 00000 f \n" +
            $"trailer\n<< /Size 4 /Root 1 0 R /XRefStm {xrefStream} >>\nstartxref\n{table}\n%%EOF\n";
        using var pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(hybrid));
        Assert.False(pdf.WasRepaired);
        Assert.Equal("Hybrid", pdf.ExtractText());
    }

    [Fact]
    public void ForgedSizeDoesNotAllocateBeyondTheFileLength()
    {
        var bytes = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Small) Tj ET").Build();
        var text = Encoding.Latin1.GetString(bytes);
        var forged = Encoding.Latin1.GetBytes(System.Text.RegularExpressions.Regex.Replace(text, @"/Size \d+", "/Size 16000000"));
        using (PdfDocument.Open(forged))
        {
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var pdf = PdfDocument.Open(forged);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("Small", pdf.Pages[0].ExtractText());
        Assert.True(allocated < 256 * 1024, $"opening allocated {allocated} bytes");
    }

    [Fact]
    public void LargeTableIsReadWithCompactEntries()
    {
        var pdf = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Many objects) Tj ET");
        for (var n = 100; n < 20100; n++)
        {
            pdf.Add(n, "<< /K 1 >>");
        }

        var bytes = pdf.Build();
        using (PdfDocument.Open(bytes))
        {
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var doc = PdfDocument.Open(bytes);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("Many objects", doc.Pages[0].ExtractText());
        Assert.IsType<PdfDictionary>(doc.GetObject(20099));
        Assert.True(allocated < 20100 * 24, $"opening allocated {allocated} bytes for 20100 objects");
    }

    [Fact]
    public void DeclaredPageCountReadsTheRootCountWithoutWalking()
    {
        using var pdf = PdfDocument.Open(TestPdf.WithPages("a", "b", "c").Build());
        Assert.Equal(3, pdf.DeclaredPageCount);
        Assert.Equal(3, pdf.PageCount);
    }

    [Theory]
    [InlineData("/Count 2", 2, 3)]
    [InlineData("/Count 99999999", null, 3)]
    [InlineData("/Count -4", null, 3)]
    [InlineData("", null, 3)]
    public void DeclaredPageCountIsWhatTheFileSaysUntilThePagesAreRead(string count, int? declared, int pages)
    {
        var bytes = TestPdf.WithPages("a", "b", "c").Build();
        var text = Encoding.Latin1.GetString(bytes).Replace("/Count 3", count, StringComparison.Ordinal);
        using var pdf = PdfDocument.Open(Encoding.Latin1.GetBytes(FixStartXref(text)));
        Assert.Equal(declared, pdf.DeclaredPageCount);
        Assert.Equal(pages, pdf.PageCount);
        Assert.Equal(pages, pdf.DeclaredPageCount);
    }

    private static string FixStartXref(string text)
    {
        var xref = text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1;
        var at = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10;
        var end = text.IndexOf('\n', at);
        return text[..at] + xref.ToString(System.Globalization.CultureInfo.InvariantCulture) + text[end..];
    }
}
