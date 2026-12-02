namespace Hypapdf.Tests;

public class TextTests
{
    private static string Text(string content, string? fonts = null)
    {
        var pdf = TestPdf.WithPages(content);
        if (fonts is not null)
        {
            pdf.Add(2, $"<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << {fonts} >> >> >>");
        }

        using var doc = PdfDocument.Open(pdf.Build());
        return doc.Pages[0].ExtractText();
    }

    [Fact]
    public void InsertsSpacesFromGapsAndLinesFromMoves()
    {
        Assert.Equal("Hello World\nNext line", Text("BT /F1 12 Tf 72 720 Td (Hello) Tj 40 0 Td (World) Tj -40 -14 Td (Next line) Tj ET"));
    }

    [Fact]
    public void KerningDoesNotSplitWordsButLargeGapsDo()
    {
        Assert.Equal("Kerned Words", Text("BT /F1 12 Tf 72 720 Td [(Ke) -20 (rned) -400 (Wo) 10 (rds)] TJ ET"));
    }

    [Fact]
    public void QuoteOperatorsMoveToNextLine()
    {
        Assert.Equal("one\ntwo\nthree", Text("BT /F1 12 Tf 14 TL 72 720 Td (one) Tj (two) ' 1 0 (three) \" ET"));
    }

    [Fact]
    public void TextMatrixAndCtmAreApplied()
    {
        Assert.Equal("Scaled\nMoved", Text("q 2 0 0 2 0 0 cm BT /F1 6 Tf 1 0 0 1 36 360 Tm (Scaled) Tj ET Q BT /F1 12 Tf 1 0 0 1 72 600 Tm (Moved) Tj ET"));
    }

    [Fact]
    public void DecodesEscapesAndHexStrings()
    {
        Assert.Equal("(a) \\ é", Text("BT /F1 12 Tf 72 720 Td (\\(a\\) \\\\ \\351) Tj ET"));
        Assert.Equal("Hex", Text("BT /F1 12 Tf 72 720 Td <486578> Tj ET"));
    }

    [Fact]
    public void DifferencesAndGlyphNamesAreMapped()
    {
        var font = "/F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /BaseEncoding /WinAnsiEncoding /Differences [65 /Euro /uni00DF /fi /a66] >> >>";
        Assert.Equal("€ßfiB", Text("BT /F1 12 Tf 72 720 Td (ABCD) Tj ET", font));
    }

    [Fact]
    public void Type0FontWithToUnicode()
    {
        var pdf = TestPdf.WithPages("BT /T0 12 Tf 72 720 Td <00010002 0003> Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /T0 30 0 R >> >> >>");
        pdf.Add(30, "<< /Type /Font /Subtype /Type0 /BaseFont /ABCDEF+Some /Encoding /Identity-H /DescendantFonts [31 0 R] /ToUnicode 32 0 R >>");
        pdf.Add(31, "<< /Type /Font /Subtype /CIDFontType2 /BaseFont /Some /DW 500 /W [1 [600 700] 3 3 250] >>");
        var cmap = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange "
            + "2 beginbfchar <0001> <0048> <0002> <00690307> endbfchar 1 beginbfrange <0003> <0004> <D83DDE00> endbfrange endcmap end end";
        pdf.AddStream(32, "", TestPdf.Ascii(cmap), deflate: true);
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("Hi̇\U0001F600", doc.Pages[0].ExtractText());
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal(3, letters.Count);
        Assert.Equal(7.2, letters[0].Width, 3);
        Assert.Equal(3.0, letters[2].Width, 3);
        Assert.Equal("Some", letters[0].FontName);
    }

    [Fact]
    public void FormXObjectsAreFollowedWithTheirMatrix()
    {
        var pdf = TestPdf.WithPages("q 1 0 0 1 0 -100 cm /Fm Do Q BT /F1 12 Tf 72 720 Td (Page) Tj ET");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /Resources << /Font << /F1 3 0 R >> /XObject << /Fm 30 0 R >> >> >>");
        pdf.AddStream(30, "/Type /XObject /Subtype /Form /BBox [0 0 600 800] /Matrix [1 0 0 1 0 50]", TestPdf.Ascii("BT /F1 12 Tf 72 720 Td (Form) Tj ET /Fm Do"));
        using var doc = PdfDocument.Open(pdf.Build());
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal(670, letters[0].Y, 3);
        Assert.Equal("Form\nPage", doc.Pages[0].ExtractText());
    }

    [Fact]
    public void InlineImagesAreSkipped()
    {
        Assert.Equal("Before After", Text("BT /F1 12 Tf 72 720 Td (Before) Tj ET BI /W 2 /H 2 /BPC 8 /CS /G ID \u0000EIÿ\u0001 EI BT /F1 12 Tf 140 720 Td (After) Tj ET"));
    }

    [Fact]
    public void DuplicateGlyphsForFakeBoldAreRemoved()
    {
        Assert.Equal("Bold", Text("BT /F1 12 Tf 72 720 Td (Bold) Tj ET BT /F1 12 Tf 72.3 720 Td (Bold) Tj ET"));
    }

    [Fact]
    public void LettersReportPositions()
    {
        var pdf = TestPdf.WithPages("BT /F1 10 Tf 2 Tc 100 200 Td (AB) Tj ET");
        using var doc = PdfDocument.Open(pdf.Build());
        var letters = doc.Pages[0].GetLetters();
        Assert.Equal(2, letters.Count);
        Assert.Equal("A", letters[0].Value);
        Assert.Equal(100, letters[0].X, 3);
        Assert.Equal(200, letters[0].Y, 3);
        Assert.Equal(100 + 6.67 + 2, letters[1].X, 2);
        Assert.Equal(10, letters[0].FontSize, 3);
        Assert.Equal("Helvetica", letters[0].FontName);
    }

    [Fact]
    public void MissingFontsAndGarbageDoNotThrow()
    {
        Assert.Equal("ok", Text("BT /Missing 12 Tf 72 720 Td (ok) Tj ET ] >> } { 1 2 3 Tj TJ cm Tm Td gs"));
        Assert.Equal(string.Empty, Text(""));
    }

    [Fact]
    public void ParallelExtractionMatchesSequential()
    {
        var pages = Enumerable.Range(1, 40).Select(i => $"BT /F1 12 Tf 72 720 Td (Page {i}) Tj ET").ToArray();
        using var doc = PdfDocument.Open(TestPdf.WithPages(pages).Build());
        var sequential = doc.ExtractText();
        using var doc2 = PdfDocument.Open(TestPdf.WithPages(pages).Build());
        Assert.Equal(sequential, doc2.ExtractText(new PdfTextOptions { MaxDegreeOfParallelism = 0 }));
        Assert.Equal(40, sequential.Split('\f').Length);
    }

    [Fact]
    public void ContentArraysAreJoined()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents [11 0 R 30 0 R] >>");
        pdf.AddStream(11, "", TestPdf.Ascii("BT /F1 12 Tf 72 720 Td (First)"), deflate: true);
        pdf.AddStream(30, "", TestPdf.Ascii("Tj ( Second) Tj ET"));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("First Second", doc.Pages[0].ExtractText());
        Assert.EndsWith("ET\n", System.Text.Encoding.ASCII.GetString(doc.Pages[0].GetContentData()), StringComparison.Ordinal);
    }

    [Fact]
    public void AnnotationAppearancesAreIncludedAndPlaced()
    {
        var pdf = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Page text) Tj ET");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R /Annots [30 0 R 31 0 R 32 0 R] >>");
        pdf.Add(30, "<< /Type /Annot /Subtype /Widget /Rect [100 100 300 120] /AP << /N 40 0 R >> >>");
        pdf.Add(31, "<< /Type /Annot /Subtype /Widget /F 2 /Rect [100 200 300 220] /AP << /N 40 0 R >> >>");
        pdf.Add(32, "<< /Type /Annot /Subtype /Widget /Rect [100 300 300 320] /AS /On /AP << /N << /On 41 0 R /Off 40 0 R >> >> >>");
        pdf.AddStream(40, "/Type /XObject /Subtype /Form /BBox [0 0 100 10] /Resources << /Font << /F1 3 0 R >> >>", TestPdf.Ascii("BT /F1 8 Tf 2 2 Td (Field value) Tj ET"));
        pdf.AddStream(41, "/Type /XObject /Subtype /Form /BBox [0 0 200 20] /Resources << /Font << /F1 3 0 R >> >>", TestPdf.Ascii("BT /F1 8 Tf 2 2 Td (Checked) Tj ET"));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("Page text\nField value\nChecked", doc.Pages[0].ExtractText());
        Assert.Equal("Page text", doc.Pages[0].ExtractText(new PdfTextOptions { IncludeAnnotations = false }));
        var field = doc.Pages[0].GetLetters().First(l => l.Value == "F");
        Assert.Equal(104, field.X, 3);
        Assert.Equal(104, field.Y, 3);
        Assert.Equal(16, field.FontSize, 3);
    }

    [Fact]
    public void AnnotationsReadForTextAreNotKeptInTheObjectCache()
    {
        var pdf = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Page text) Tj ET");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R /Annots [30 0 R 31 0 R] >>");
        pdf.Add(30, "<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /A << /S /URI /URI (https://example.org) >> >>");
        pdf.Add(31, "<< /Type /Annot /Subtype /Widget /Rect [100 100 300 120] /AP << /N 40 0 R >> >>");
        pdf.AddStream(40, "/Type /XObject /Subtype /Form /BBox [0 0 100 10] /Resources << /Font << /F1 3 0 R >> >>", TestPdf.Ascii("BT /F1 8 Tf 2 2 Td (Field value) Tj ET"));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("Page text\nField value", doc.Pages[0].ExtractText());
        Assert.False(doc.Store.IsCached(30));
        Assert.False(doc.Store.IsCached(31));
        Assert.True(doc.Store.IsCached(40));
        Assert.Equal("Page text\nField value", doc.Pages[0].ExtractText());
        Assert.IsType<PdfDictionary>(doc.GetObject(30));
        Assert.True(doc.Store.IsCached(30));
        Assert.Equal("Page text\nField value", doc.Pages[0].ExtractText());
        Assert.Equal("https://example.org", Assert.Single(doc.Pages[0].GetLinks()).Uri);
    }

    [Fact]
    public void ReusedInterpreterResolvesFontsOfTheNewDocument()
    {
        var first = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (AB) Tj ET").Build();
        var second = TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (AB) Tj ET")
            .Add(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Differences [65 /X /Y] >> >>")
            .Build();
        using (var a = PdfDocument.Open(first))
        {
            Assert.Equal("AB", a.Pages[0].ExtractText());
        }

        using var b = PdfDocument.Open(second);
        Assert.Equal("XY", b.Pages[0].ExtractText());
    }

    [Fact]
    public void ExtractedDocumentCanBeCollected()
    {
        var weak = ExtractAndForget();
        for (var i = 0; i < 3 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void NestedFormsReuseOperandBuffers()
    {
        var pdf = new TestPdf();
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R >>");
        pdf.Add(2, "<< /Type /Pages /Kids [10 0 R] /Count 1 /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> /XObject << /A 30 0 R /B 31 0 R >> >> >>");
        pdf.Add(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R >>");
        pdf.AddStream(11, "", TestPdf.Ascii("/A Do q 1 0 0 1 0 -400 cm /A Do Q"));
        pdf.AddStream(30, "/Type /XObject /Subtype /Form /BBox [0 0 600 800]", TestPdf.Ascii("BT /F1 12 Tf 72 700 Td (\\(a\\)) Tj ET /B Do"));
        pdf.AddStream(31, "/Type /XObject /Subtype /Form /BBox [0 0 600 800]", TestPdf.Ascii("BT /F1 12 Tf 72 600 Td (b\\101) Tj ET"));
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal("(a)\nbA\n(a)\nbA", doc.Pages[0].ExtractText());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ExtractAndForget()
    {
        var doc = PdfDocument.Open(TestPdf.WithPages("BT /F1 12 Tf 72 720 Td (Gone) Tj ET").Build());
        Assert.Equal("Gone", doc.Pages[0].ExtractText());
        Assert.NotEmpty(doc.Pages[0].GetWords());
        Assert.NotEmpty(doc.Pages[0].GetLetters());
        return new WeakReference(doc);
    }
}
