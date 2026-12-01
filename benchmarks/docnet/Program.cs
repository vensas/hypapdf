using Benchmarks;
using Docnet.Core;
using Docnet.Core.Models;

return Runner.Main(new DocnetLibrary(), args);

/// <summary>Docnet.Core wraps the native PDFium library (the engine of Chrome's PDF viewer).</summary>
internal sealed class DocnetLibrary : IPdfLibrary
{
    private static readonly PageDimensions Dimensions = new(1, 1);

    public string Name => "Docnet";

    public int Open(byte[] pdf)
    {
        using var doc = DocLib.Instance.GetDocReader(pdf, Dimensions);
        return doc.GetPageCount();
    }

    public long ExtractText(byte[] pdf)
    {
        using var doc = DocLib.Instance.GetDocReader(pdf, Dimensions);
        var total = 0L;
        var count = doc.GetPageCount();
        for (var i = 0; i < count; i++)
        {
            using var page = doc.GetPageReader(i);
            total += Runner.CountNonWhitespace(page.GetText());
        }

        return total;
    }
}
