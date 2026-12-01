using Benchmarks;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Listener;

return Runner.Main(new ITextLibrary(), args);

/// <summary>iText 9 (AGPL), with the content-order SimpleTextExtractionStrategy, the closest to Hypapdf's output.</summary>
internal sealed class ITextLibrary : IPdfLibrary
{
    public string Name => "iText";

    public int Open(byte[] pdf)
    {
        using var reader = new PdfReader(new MemoryStream(pdf));
        reader.SetUnethicalReading(true);
        using var doc = new PdfDocument(reader);
        return doc.GetNumberOfPages();
    }

    public long ExtractText(byte[] pdf)
    {
        using var reader = new PdfReader(new MemoryStream(pdf));
        reader.SetUnethicalReading(true);
        using var doc = new PdfDocument(reader);
        var total = 0L;
        for (var i = 1; i <= doc.GetNumberOfPages(); i++)
        {
            total += Runner.CountNonWhitespace(PdfTextExtractor.GetTextFromPage(doc.GetPage(i), new SimpleTextExtractionStrategy()));
        }

        return total;
    }
}
