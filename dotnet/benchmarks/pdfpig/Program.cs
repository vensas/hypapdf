using Benchmarks;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

return Runner.Main(new PdfPigLibrary(), args);

internal sealed class PdfPigLibrary : IPdfLibrary
{
    public string Name => "PdfPig";

    public int Open(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.NumberOfPages;
    }

    public long ExtractText(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        var total = 0L;
        foreach (var page in doc.GetPages())
        {
            total += Runner.CountNonWhitespace(ContentOrderTextExtractor.GetText(page));
        }

        return total;
    }
}
