namespace Hypapdf.Tests;

public class LayoutTests
{
    private static PdfPage Page(string content, out PdfDocument doc)
    {
        doc = PdfDocument.Open(TestPdf.WithPages(content).Build());
        return doc.Pages[0];
    }

    [Fact]
    public void InterleavedColumnsAreReadColumnByColumn()
    {
        var content = "BT /F1 16 Tf 72 740 Td (Title across both columns) Tj ET "
            + "BT /F1 10 Tf 72 700 Td (left one) Tj 250 0 Td (right one) Tj ET "
            + "BT /F1 10 Tf 72 688 Td (left two) Tj 250 0 Td (right two) Tj ET "
            + "BT /F1 10 Tf 72 676 Td (left three) Tj 250 0 Td (right three) Tj ET "
            + "BT /F1 8 Tf 300 40 Td (Page 1) Tj ET";
        var page = Page(content, out var doc);
        using (doc)
        {
            var text = page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder });
            Assert.Equal("Title across both columns\n\nleft one\nleft two\nleft three\n\nright one\nright two\nright three\n\nPage 1", text);
            Assert.StartsWith("Title across both columns\nleft one right one", page.ExtractText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WordsHaveBoundsFontAndRotation()
    {
        var page = Page("BT /F1 10 Tf 100 200 Td (Hello World) Tj ET q 0 1 -1 0 300 300 cm BT /F1 10 Tf 0 0 Td (Up) Tj ET Q", out var doc);
        using (doc)
        {
            var words = page.GetWords();
            Assert.Equal(["Hello", "World", "Up"], words.Select(w => w.Text));
            var hello = words[0];
            Assert.Equal(100, hello.Bounds.Left, 3);
            Assert.Equal(100 + 22.78, hello.Bounds.Right, 2);
            Assert.Equal(198, hello.Bounds.Bottom, 3);
            Assert.Equal(208, hello.Bounds.Top, 3);
            Assert.Equal(10, hello.FontSize, 3);
            Assert.Equal("Helvetica", hello.FontName);
            Assert.Equal(0, hello.Rotation);
            Assert.Equal(90, words[2].Rotation, 3);
            Assert.Equal(300, words[2].Bounds.Bottom, 3);
            Assert.Equal("Hello", hello.ToString());
        }
    }

    [Fact]
    public void LinesAndBlocks()
    {
        var content = "BT /F1 10 Tf 72 700 Td (First line of a) Tj 0 -12 Td (paragraph here.) Tj 0 -40 Td (Second paragraph.) Tj ET "
            + "BT /F1 10 Tf 72 600 Td (Name) Tj 200 0 Td (Value) Tj ET";
        var page = Page(content, out var doc);
        using (doc)
        {
            var blocks = page.GetTextBlocks();
            Assert.Equal(["First line of a\nparagraph here.", "Second paragraph.", "Name", "Value"], blocks.Select(b => b.Text));
            var first = blocks[0];
            Assert.Equal(2, first.Lines.Count);
            Assert.Equal(["First", "line", "of", "a"], first.Lines[0].Words.Select(w => w.Text));
            Assert.Equal(first.Lines[0].Bounds.Left, first.Bounds.Left);
            Assert.True(first.Bounds.Top > first.Lines[1].Bounds.Top);
            Assert.Equal("paragraph here.", first.Lines[1].ToString());
            Assert.Equal("Second paragraph.", blocks[1].ToString());
        }
    }

    [Fact]
    public void SuperscriptsStayOnTheirLine()
    {
        var page = Page("BT /F1 10 Tf 72 700 Td (E = mc) Tj 5 Ts /F1 6 Tf (2) Tj 0 Ts /F1 10 Tf ( holds) Tj ET", out var doc);
        using (doc)
        {
            Assert.Equal("E = mc2 holds", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder }));
        }
    }

    [Fact]
    public void FakeBoldWordsAreRemovedOnce()
    {
        var page = Page("BT /F1 10 Tf 72 700 Td (Bold) Tj ET BT /F1 10 Tf 72.4 700 Td (Bold) Tj ET", out var doc);
        using (doc)
        {
            Assert.Single(page.GetWords());
            Assert.Equal(2, page.GetWords(new PdfTextOptions { RemoveDuplicateGlyphs = false }).Count);
        }
    }

    [Fact]
    public void EmptyPagesAndDocumentLevelReadingOrder()
    {
        using var doc = PdfDocument.Open(TestPdf.WithPages("", "BT /F1 10 Tf 72 700 Td (A) Tj 300 0 Td (B) Tj ET").Build());
        Assert.Empty(doc.Pages[0].GetTextBlocks());
        Assert.Equal("\fA\n\nB", doc.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder }));
    }
}
