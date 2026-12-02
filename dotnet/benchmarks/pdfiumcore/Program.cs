using System.Runtime.InteropServices;
using Benchmarks;
using PDFiumCore;

return Runner.Main(new PdfiumLibrary(), args);

/// <summary>PDFium (the engine of Chrome's PDF viewer) called directly through the PDFiumCore bindings.</summary>
internal sealed unsafe class PdfiumLibrary : IPdfLibrary
{
    static PdfiumLibrary() => fpdfview.FPDF_InitLibrary();

    public string Name => "PDFium";

    public int Open(byte[] pdf)
    {
        fixed (byte* p = pdf)
        {
            var doc = fpdfview.FPDF_LoadMemDocument((IntPtr)p, pdf.Length, null);
            if (doc is null)
            {
                throw new InvalidOperationException($"PDFium error {fpdfview.FPDF_GetLastError()}");
            }

            try
            {
                return fpdfview.FPDF_GetPageCount(doc);
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }
    }

    public long ExtractText(byte[] pdf)
    {
        fixed (byte* p = pdf)
        {
            var doc = fpdfview.FPDF_LoadMemDocument((IntPtr)p, pdf.Length, null);
            if (doc is null)
            {
                throw new InvalidOperationException($"PDFium error {fpdfview.FPDF_GetLastError()}");
            }

            try
            {
                var total = 0L;
                var buffer = new ushort[4096];
                var count = fpdfview.FPDF_GetPageCount(doc);
                for (var i = 0; i < count; i++)
                {
                    var page = fpdfview.FPDF_LoadPage(doc, i);
                    var text = fpdf_text.FPDFTextLoadPage(page);
                    var chars = fpdf_text.FPDFTextCountChars(text);
                    if (buffer.Length < chars + 1)
                    {
                        buffer = new ushort[chars + 1];
                    }

                    var written = fpdf_text.FPDFTextGetText(text, 0, chars, ref buffer[0]);
                    total += Runner.CountNonWhitespace(new string(MemoryMarshal.Cast<ushort, char>(buffer.AsSpan(0, Math.Max(0, written - 1)))));
                    fpdf_text.FPDFTextClosePage(text);
                    fpdfview.FPDF_ClosePage(page);
                }

                return total;
            }
            finally
            {
                fpdfview.FPDF_CloseDocument(doc);
            }
        }
    }
}
