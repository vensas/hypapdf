namespace Hypapdf.Tests;

public class NavigationTests
{
    [Fact]
    public async Task ReadsOutlinesAndLinksMadeByReportLab()
    {
        using var pdf = await PdfDocument.OpenAsync(Path.Combine(AppContext.BaseDirectory, "testdata", "navigation.pdf"));
        var outline = pdf.Outlines;
        Assert.Equal(["Introduction", "Methods", "Results"], outline.Select(o => o.Title));
        Assert.Equal([1, 2, 3], outline.Select(o => o.PageNumber));
        Assert.False(outline[1].IsOpen);
        var details = Assert.Single(outline[1].Children);
        Assert.Equal("Details", details.Title);
        Assert.Equal(2, details.PageNumber);
        Assert.Equal(PdfDestinationFit.FitHorizontal, details.Destination!.Fit);
        Assert.Equal(500, details.Destination.Top);
        Assert.Equal(PdfDestinationFit.Xyz, outline[0].Destination!.Fit);
        Assert.Equal("Methods (page 2)", outline[1].ToString());

        var links = pdf.Pages[0].GetLinks();
        Assert.Equal(2, links.Count);
        Assert.Equal(3, links[0].PageNumber);
        Assert.Equal(new PdfRectangle(72, 685, 200, 705), links[0].Bounds);
        Assert.Null(links[0].Uri);
        Assert.Equal("https://example.org/hypapdf", links[1].Uri);
        Assert.Equal(0, links[1].PageNumber);
        Assert.Equal("https://example.org/hypapdf", links[1].ToString());
        Assert.Empty(pdf.Pages[2].GetLinks());
    }

    [Fact]
    public void NamedDestinationsActionsAndCycles()
    {
        var pdf = TestPdf.WithPages("x", "y");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /Outlines 30 0 R /Names << /Dests 40 0 R >> /Dests << /old [12 0 R /Fit] >> >>");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R /Annots [50 0 R 51 0 R 52 0 R 53 0 R 54 0 R] >>");
        pdf.Add(30, "<< /First 31 0 R /Last 33 0 R >>");
        pdf.Add(31, "<< /Title (Named) /Dest (chapter) /Next 32 0 R /Count 1 /First 34 0 R >>");
        pdf.Add(32, "<< /Title (Old style) /Dest /old /Next 33 0 R >>");
        pdf.Add(33, "<< /Title (Loop) /A << /S /GoTo /D [10 0 R /FitR 1 2 3 4] >> /Next 31 0 R >>");
        pdf.Add(34, "<< /Title <FEFF00DC0062006500720073006900630068007400> /A << /S /URI /URI (mailto:a@b.c) >> >>");
        pdf.Add(40, "<< /Kids [41 0 R] >>");
        pdf.Add(41, "<< /Limits [(a) (z)] /Names [(chapter) << /D [12 0 R /XYZ 10 20 1.5] >>] >>");
        pdf.Add(50, "<< /Subtype /Link /Rect [0 0 10 10] /A << /S /GoToR /F (other.pdf) /D [4 /Fit] >> >>");
        pdf.Add(51, "<< /Subtype /Link /Rect [0 0 10 10] /A << /S /GoToR /F << /UF (named.pdf) >> /D (target) >> >>");
        pdf.Add(52, "<< /Subtype /Link /Rect [0 0 10 10] /A << /S /Launch /F (app.exe) >> >>");
        pdf.Add(53, "<< /Subtype /Link /Rect [0 0 10 10] /Dest /missing >>");
        pdf.Add(54, "<< /Subtype /Text /Rect [0 0 10 10] >>");
        using var doc = PdfDocument.Open(pdf.Build());

        var outline = doc.Outlines;
        Assert.Equal(["Named", "Old style", "Loop"], outline.Select(o => o.Title));
        Assert.Equal("chapter", outline[0].DestinationName);
        Assert.Equal(new PdfDestination(2, PdfDestinationFit.Xyz, 10, 20, 1.5), outline[0].Destination);
        Assert.True(outline[0].IsOpen);
        Assert.Equal("Übersicht", outline[0].Children[0].Title);
        Assert.Equal("mailto:a@b.c", outline[0].Children[0].Uri);
        Assert.Equal(new PdfDestination(2, PdfDestinationFit.Fit, null, null, null), outline[1].Destination);
        Assert.Equal(new PdfDestination(1, PdfDestinationFit.FitRectangle, 1, 4, null), outline[2].Destination);

        var links = doc.Pages[0].GetLinks();
        Assert.Equal(4, links.Count);
        Assert.Equal("other.pdf", links[0].RemoteFile);
        Assert.Equal(5, links[0].Destination!.PageNumber);
        Assert.Equal(0, links[0].PageNumber);
        Assert.Equal("named.pdf", links[1].RemoteFile);
        Assert.Equal("target", links[1].DestinationName);
        Assert.Equal("app.exe", links[2].RemoteFile);
        Assert.Null(links[3].Destination);
        Assert.Equal("missing", links[3].DestinationName);
        Assert.Equal("missing", links[3].ToString());

        using var plain = PdfDocument.Open(TestPdf.WithPages("x").Build());
        Assert.Empty(plain.Outlines);
        Assert.Empty(plain.Pages[0].GetLinks());
    }
}
