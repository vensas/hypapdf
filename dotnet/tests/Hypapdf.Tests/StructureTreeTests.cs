using System.Text;

namespace Hypapdf.Tests;

public class StructureTreeTests
{
    private static readonly PdfTextOptions Structure = new() { Layout = PdfTextLayout.StructureOrder };
    private static readonly PdfTextOptions Geometric = new() { Layout = PdfTextLayout.ReadingOrder };

    /// <summary>
    /// A one-page tagged document: catalog 1, pages 2, Helvetica 3, page 10 with content 11 and resources
    /// <paramref name="resources"/>, structure tree root 20 whose /K is <paramref name="rootKids"/>; further objects
    /// (structure elements from 21) come from <paramref name="objects"/>.
    /// </summary>
    private static PdfDocument Tagged(string content, string rootKids, Dictionary<int, string>? objects = null, string resources = "", string markInfo = "<< /Marked true >>", string rootExtra = "", string? secondPage = null)
    {
        var pdf = new TestPdf();
        var kids = secondPage is null ? "10 0 R" : "10 0 R 12 0 R";
        pdf.Add(1, $"<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 20 0 R /MarkInfo {markInfo} >>");
        pdf.Add(2, $"<< /Type /Pages /Kids [{kids}] /Count {(secondPage is null ? 1 : 2)} /MediaBox [0 0 612 792] >>");
        pdf.Add(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        pdf.Add(10, $"<< /Type /Page /Parent 2 0 R /Contents 11 0 R /StructParents 0 /Resources << /Font << /F1 3 0 R >> {resources} >> >>");
        pdf.AddStream(11, "", TestPdf.Ascii(content));
        if (secondPage is not null)
        {
            pdf.Add(12, "<< /Type /Page /Parent 2 0 R /Contents 13 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            pdf.AddStream(13, "", TestPdf.Ascii(secondPage));
        }

        pdf.Add(20, $"<< /Type /StructTreeRoot /K {rootKids} {rootExtra} >>");
        foreach (var (number, body) in objects ?? [])
        {
            if (body.StartsWith("stream:", StringComparison.Ordinal))
            {
                var parts = body["stream:".Length..].Split('|', 2);
                pdf.AddStream(number, parts[0], TestPdf.Ascii(parts[1]));
            }
            else
            {
                pdf.Add(number, body);
            }
        }

        return PdfDocument.Open(pdf.Build());
    }

    private static string Text(string mcid, double y, string text, string tag = "P") => $"/{tag} << /MCID {mcid} >> BDC BT /F1 10 Tf 72 {y} Td ({text}) Tj ET EMC ";

    [Fact]
    public void TaggedPageIsReadInStructureOrder()
    {
        var content = Text("1", 700, "Body text") + "/H1 << /MCID 0 >> BDC BT /F1 16 Tf 72 600 Td (Heading) Tj ET EMC";
        using var doc = Tagged(content, "21 0 R", new()
        {
            [21] = "<< /Type /StructElem /S /Document /P 20 0 R /K [22 0 R 23 0 R] >>",
            [22] = "<< /Type /StructElem /S /H1 /P 21 0 R /Pg 10 0 R /K 0 >>",
            [23] = "<< /Type /StructElem /S /P /P 21 0 R /Pg 10 0 R /K 1 >>",
        });

        Assert.True(doc.IsTagged);
        var page = doc.Pages[0];
        Assert.Equal("Heading\n\nBody text", page.ExtractText(Structure));
        Assert.Equal(["Heading", "Body text"], page.GetTextBlocks(Structure).Select(b => b.Text));
        Assert.Equal("Body text\nHeading", page.ExtractText());
    }

    [Fact]
    public void ReadingOrderIgnoresTheStructureTree()
    {
        var content = Text("1", 700, "Body text") + Text("0", 600, "Heading");
        using var doc = Tagged(content, "[21 0 R 22 0 R]", new()
        {
            [21] = "<< /S /H1 /P 20 0 R /Pg 10 0 R /K 0 >>",
            [22] = "<< /S /P /P 20 0 R /Pg 10 0 R /K 1 >>",
        });

        Assert.Equal("Body text\n\nHeading", doc.Pages[0].ExtractText(Geometric));
        Assert.Equal(["Body text", "Heading"], doc.Pages[0].GetTextBlocks().Select(b => b.Text));
        Assert.Equal("Heading\n\nBody text", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void ContentReferencesAreResolvedThroughMcrPropertiesFormsAndInheritedPages()
    {
        var content = "/Span /MC0 BDC BT /F1 10 Tf 72 700 Td (first) Tj ET EMC "
            + "/P << /MCID 1 >> BDC /Fm1 Do EMC "
            + Text("2", 500, "third")
            + "/Fm2 Do "
            + Text("3", 300, "Hello") + "/Span << /MCID 4 >> BDC BT /F1 10 Tf 72 288 Td (World) Tj ET EMC";
        var resources = "/Properties << /MC0 << /MCID 0 >> >> /XObject << /Fm1 30 0 R /Fm2 31 0 R >>";
        using var doc = Tagged(content, "21 0 R", new()
        {
            [21] = "<< /S /Document /Pg 10 0 R /K [26 0 R 25 0 R 24 0 R 23 0 R 22 0 R] >>",
            [22] = "<< /S /P /K [27 0 R] >>",
            [27] = "<< /S /Span /K 0 >>",
            [23] = "<< /S /P /K << /Type /MCR /MCID 1 >> >>",
            [24] = "<< /S /P /K 2 >>",
            [25] = "<< /S /P /K << /Type /MCR /Pg 10 0 R /Stm 31 0 R /MCID 0 >> >>",
            [26] = "<< /S /P /K [3 28 0 R] >>",
            [28] = "<< /S /Span /K 4 >>",
            [30] = "stream:/Type /XObject /Subtype /Form /BBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >>|BT /F1 10 Tf 72 600 Td (second) Tj ET",
            [31] = "stream:/Type /XObject /Subtype /Form /BBox [0 0 612 792] /StructParents 1 /Resources << /Font << /F1 3 0 R >> >>|/P << /MCID 0 >> BDC BT /F1 10 Tf 72 400 Td (fourth) Tj ET EMC",
        }, resources);

        Assert.Equal("Hello\nWorld\n\nfourth\n\nthird\n\nsecond\n\nfirst", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void ListLabelsAndTableRowsStayOnTheirLine()
    {
        var content = "/Lbl << /MCID 0 >> BDC BT /F1 10 Tf 72 700 Td (1.) Tj ET EMC "
            + "/P << /MCID 1 >> BDC BT /F1 10 Tf 90 700 Td (first item) Tj ET EMC "
            + "/Artifact BMC BT /F1 10 Tf 132 700 Td (. . . . .) Tj ET EMC "
            + "/P << /MCID 2 >> BDC BT /F1 10 Tf 162 700 Td (7) Tj ET EMC";
        using var doc = Tagged(content, "21 0 R", new()
        {
            [21] = "<< /S /L /Pg 10 0 R /K 22 0 R >>",
            [22] = "<< /S /LI /K [23 0 R 24 0 R] >>",
            [23] = "<< /S /Lbl /K 0 >>",
            [24] = "<< /S /LBody /K [25 0 R 26 0 R] >>",
            [25] = "<< /S /P /K 1 >>",
            [26] = "<< /S /Reference /K 2 >>",
        });

        Assert.Equal("1. first item . . . . . 7", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void TableCellsAreReadRowByRow()
    {
        var content = Text("0", 700, "Day") + Text("2", 688, "Monday") + Text("1", 700, "Temp", "TD").Replace("72 700", "200 700", StringComparison.Ordinal)
            + Text("3", 688, "23").Replace("72 688", "200 688", StringComparison.Ordinal);
        using var doc = Tagged(content, "21 0 R", new()
        {
            [21] = "<< /S /Table /Pg 10 0 R /K [22 0 R 23 0 R] >>",
            [22] = "<< /S /TR /K [24 0 R 25 0 R] >>",
            [23] = "<< /S /TR /K [26 0 R 27 0 R] >>",
            [24] = "<< /S /TH /K 0 >>",
            [25] = "<< /S /TH /K 1 >>",
            [26] = "<< /S /TD /K 2 >>",
            [27] = "<< /S /TD /K 3 >>",
        });

        Assert.Equal(["Day", "Temp", "Monday", "23"], doc.Pages[0].GetTextBlocks(Structure).Select(b => b.Text));
        Assert.Equal(["Day\nMonday", "Temp\n23"], doc.Pages[0].GetTextBlocks(Geometric).Select(b => b.Text));
    }

    [Fact]
    public void ArtifactsCanBeLeftOut()
    {
        var content = "/Artifact BMC BT /F1 8 Tf 72 760 Td (Running header) Tj ET EMC "
            + Text("0", 700, "Body text")
            + "/Artifact << /Type /Pagination /Subtype /Footer >> BDC BT /F1 8 Tf 300 40 Td (Page 1) Tj ET EMC";
        using var doc = Tagged(content, "21 0 R", new() { [21] = "<< /S /P /Pg 10 0 R /K 0 >>" });
        var page = doc.Pages[0];
        var without = new PdfTextOptions { IncludeArtifacts = false };

        Assert.Equal("Running header\n\nBody text\n\nPage 1", page.ExtractText(Structure));
        Assert.Equal("Running header\nBody text\nPage 1", page.ExtractText());
        Assert.Equal("Body text", page.ExtractText(without));
        Assert.Equal(["Body", "text"], page.GetWords(without).Select(w => w.Text));
        Assert.Equal("Body text", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.StructureOrder, IncludeArtifacts = false }));
        Assert.Equal("Body text", page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder, IncludeArtifacts = false }));
    }

    [Fact]
    public void ArtifactsCanBeLeftOutOfUntaggedPages()
    {
        using var doc = PdfDocument.Open(TestPdf.WithPages("/Artifact BMC BT /F1 8 Tf 72 760 Td (Header) Tj ET EMC BT /F1 10 Tf 72 700 Td (Text) Tj ET").Build());
        Assert.False(doc.IsTagged);
        Assert.Equal("Header\nText", doc.Pages[0].ExtractText());
        Assert.Equal("Text", doc.Pages[0].ExtractText(new PdfTextOptions { IncludeArtifacts = false }));
    }

    [Fact]
    public void SuspectTagsFallBackToTheGeometricOrder()
    {
        var content = Text("1", 700, "Body text") + Text("0", 600, "Heading");
        var tree = new Dictionary<int, string>
        {
            [21] = "<< /S /H1 /P 20 0 R /Pg 10 0 R /K 0 >>",
            [22] = "<< /S /P /P 20 0 R /Pg 10 0 R /K 1 >>",
        };
        using var doc = Tagged(content, "[21 0 R 22 0 R]", tree, markInfo: "<< /Marked true /Suspects true >>");

        Assert.True(doc.IsTagged);
        Assert.Equal("Body text\n\nHeading", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void PagesWithMostlyUntaggedTextFallBackToTheGeometricOrder()
    {
        var content = Text("0", 600, "Tag") + "BT /F1 10 Tf 72 700 Td (A long line of untagged text) Tj ET";
        using var doc = Tagged(content, "21 0 R", new() { [21] = "<< /S /P /Pg 10 0 R /K 0 >>" }, secondPage: "BT /F1 10 Tf 72 700 Td (Not in the tree) Tj ET");

        Assert.Equal("A long line of untagged text\n\nTag", doc.Pages[0].ExtractText(Structure));
        Assert.Equal("Not in the tree", doc.Pages[1].ExtractText(Structure));
    }

    [Fact]
    public void UntaggedDocumentsKeepTheirOutput()
    {
        var content = "BT /F1 10 Tf 72 700 Td (left one) Tj 250 0 Td (right one) Tj ET /P << /MCID 0 >> BDC BT /F1 10 Tf 72 688 Td (left two) Tj ET EMC";
        using var doc = PdfDocument.Open(TestPdf.WithPages(content).Build());
        Assert.False(doc.IsTagged);
        Assert.Equal("left one\nleft two\n\nright one", doc.Pages[0].ExtractText(Structure));
        Assert.Equal(doc.Pages[0].ExtractText(Structure), doc.Pages[0].ExtractText(Geometric));
    }

    [Fact]
    public void MarkedContentNestingIsKeptAcrossFormsAndBrokenOperators()
    {
        var content = "/P << /ActualText (x) /Nested << /MCID 9 >> /MCID 0 >> BDC /Fm1 Do BT /F1 10 Tf 72 700 Td (after) Tj ET EMC "
            + "EMC EMC /Span BMC "
            + Text("1", 600, "second");
        using var doc = Tagged(content, "[21 0 R 22 0 R]", new()
        {
            [21] = "<< /S /P /Pg 10 0 R /K 1 >>",
            [22] = "<< /S /P /Pg 10 0 R /K 0 >>",
            [30] = "stream:/Type /XObject /Subtype /Form /BBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >>|EMC EMC /Artifact BMC BT /F1 10 Tf 72 500 Td (inside) Tj ET",
        }, resources: "/XObject << /Fm1 30 0 R >>");

        Assert.Equal("second\n\nafter\n\ninside", doc.Pages[0].ExtractText(Structure));
        Assert.Equal("after\nsecond", doc.Pages[0].ExtractText(new PdfTextOptions { IncludeArtifacts = false }));
    }

    [Fact]
    public void DeeplyNestedMarkedContentIsBounded()
    {
        var content = new StringBuilder();
        for (var i = 0; i < 3000; i++)
        {
            content.Append("/Span BMC ");
        }

        content.Append(Text("0", 700, "deep"));
        for (var i = 0; i < 3000; i++)
        {
            content.Append("EMC ");
        }

        content.Append("/Artifact BMC BT /F1 10 Tf 72 600 Td (artifact) Tj ET EMC");
        using var doc = Tagged(content.ToString(), "21 0 R", new() { [21] = "<< /S /P /Pg 10 0 R /K 0 >>" });

        Assert.Equal("deep", doc.Pages[0].ExtractText(new PdfTextOptions { IncludeArtifacts = false }));
    }

    [Fact]
    public void CyclesInTheTreeAreWalkedOnce()
    {
        var content = Text("1", 700, "one") + Text("0", 600, "zero");
        using var doc = Tagged(content, "[21 0 R 21 0 R]", new()
        {
            [21] = "<< /S /Div /Pg 10 0 R /K [22 0 R 21 0 R 20 0 R] >>",
            [22] = "<< /S /P /K [0 21 0 R 23 0 R] >>",
            [23] = "<< /S /P /K [22 0 R 1] >>",
        });

        Assert.Equal("zero\n\none", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void DeepTreesAreCutOffAtTheDepthLimit()
    {
        var objects = new Dictionary<int, string>();
        const int Depth = 2000;
        for (var i = 0; i < Depth; i++)
        {
            objects[100 + i] = i == Depth - 1 ? "<< /S /P /K 0 >>" : $"<< /S /Div /K {101 + i} 0 R >>";
        }

        objects[21] = "<< /S /P /Pg 10 0 R /K [100 0 R 1] >>";
        var content = Text("1", 700, "shallow") + Text("0", 600, "deepest");
        using var doc = Tagged(content, "21 0 R", objects);

        Assert.Equal("shallow\n\ndeepest", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void HugeKidArraysAreBounded()
    {
        var kids = new StringBuilder("[1 ");
        for (var i = 0; i < 1_100_000; i++)
        {
            kids.Append("7 ");
        }

        kids.Append("22 0 R]");
        var content = Text("0", 700, "zero") + Text("1", 600, "one");
        using var doc = Tagged(content, "21 0 R", new() { [21] = $"<< /S /P /Pg 10 0 R /K {kids} >>", [22] = "<< /S /P /Pg 10 0 R /K 0 >>" });

        Assert.Equal("zero\n\none", doc.Pages[0].ExtractText(Geometric));
        Assert.Equal(["zero", "one"], doc.Pages[0].GetTextBlocks(Structure).Select(b => b.Text));
    }

    [Fact]
    public void BrokenReferencesAreIgnored()
    {
        var content = Text("0", 700, "zero") + Text("1", 600, "one") + Text("2", 500, "two");
        using var doc = Tagged(content, "[21 0 R 3 0 R (text) 7.5 null 99 0 R]", new()
        {
            [21] = "<< /S /A /Pg 10 0 R /K [99 -1 << /Type /MCR /MCID -4 >> << /Type /MCR /Stm 3 0 R /MCID 0 >> << /Type /OBJR /Obj 10 0 R >> 22 0 R 23 0 R 24 0 R] >>",
            [22] = "<< /S /B /Pg 3 0 R /K 0 >>",
            [23] = "<< /S /P /K 2 >>",
            [24] = "<< /S /P /K [1 [0]] >>",
        }, rootExtra: "/RoleMap << /A /B /B /A >>");

        Assert.Equal("zero\n\ntwo\n\none", doc.Pages[0].ExtractText(Structure));
    }

    [Fact]
    public void RoleMapDecidesWhetherAnElementStartsABlock()
    {
        var content = Text("0", 700, "Hello") + Text("1", 688, "World");
        using var doc = Tagged(content, "21 0 R", new()
        {
            [21] = "<< /S /Para /Pg 10 0 R /K [0 22 0 R] >>",
            [22] = "<< /S /Para /K 1 >>",
        }, rootExtra: "/RoleMap << /Para /P >>");

        Assert.Equal(["Hello", "World"], doc.Pages[0].GetTextBlocks(Structure).Select(b => b.Text));
    }

    [Fact]
    public void BrokenStructureTreeRootIsNotTagged()
    {
        var pdf = TestPdf.WithPages("BT /F1 10 Tf 72 700 Td (Text) Tj ET");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 5 >>");
        using var doc = PdfDocument.Open(pdf.Build());

        Assert.False(doc.IsTagged);
        Assert.Equal("Text", doc.Pages[0].ExtractText(Structure));
    }
}
