using Benchmarks;
using MuPDF.NET;

return Runner.Main(new MuPdfLibrary(), args);

/// <summary>MuPDF.NET (AGPL), the .NET binding of the native MuPDF engine.</summary>
internal sealed class MuPdfLibrary : IPdfLibrary
{
    public string Name => "MuPDF";

    public int Open(byte[] pdf)
    {
        var doc = new Document(stream: pdf, fileType: "pdf");
        try
        {
            return doc.PageCount;
        }
        finally
        {
            doc.Close();
        }
    }

    public long ExtractText(byte[] pdf)
    {
        var doc = new Document(stream: pdf, fileType: "pdf");
        try
        {
            var total = 0L;
            for (var i = 0; i < doc.PageCount; i++)
            {
                total += Runner.CountNonWhitespace((string)doc.LoadPage(i).GetText("text", clipRect: null!));
            }

            return total;
        }
        finally
        {
            doc.Close();
        }
    }
}
