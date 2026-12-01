using Benchmarks;
using PdfSharp.Pdf.IO;

return Runner.Main(new PdfSharpLibrary(), args);

/// <summary>PDFsharp has no text extraction; it is measured for opening only.</summary>
internal sealed class PdfSharpLibrary : IPdfLibrary
{
    public string Name => "PDFsharp";

    public int Open(byte[] pdf)
    {
        using var stream = new MemoryStream(pdf, writable: false);
        using var doc = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    public long ExtractText(byte[] pdf) => -1;
}
