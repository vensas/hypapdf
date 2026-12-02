using Benchmarks;
using Hypapdf;

return Runner.Main(new HypapdfLibrary(), args);

internal sealed class HypapdfLibrary : IPdfLibrary
{
    private static readonly PdfTextOptions Parallel = new() { MaxDegreeOfParallelism = 0 };

    public string Name => "Hypapdf";

    public int Open(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.PageCount;
    }

    public long ExtractText(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        var total = 0L;
        foreach (var page in doc.Pages)
        {
            total += Runner.CountNonWhitespace(page.ExtractText());
        }

        return total;
    }

    public long ExtractTextParallel(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return Runner.CountNonWhitespace(doc.ExtractText(Parallel));
    }
}
