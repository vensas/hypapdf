using System.Text;

namespace Hypapdf.Tests;

public class EmbeddedFileTests
{
    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "testdata", name);

    [Theory]
    [InlineData("attachments.pdf")]
    [InlineData("encrypted-attachments.pdf")]
    public async Task ReadsZugferdInvoiceAttachedByPypdf(string file)
    {
        using var pdf = await PdfDocument.OpenAsync(Path(file));
        var files = pdf.EmbeddedFiles;
        Assert.Equal(["Hinweise ü.txt", "factur-x.xml"], files.Select(f => f.Name));

        var invoice = files[1];
        Assert.Same(invoice, pdf.GetEmbeddedFile("factur-x.xml"));
        Assert.Same(invoice, pdf.GetEmbeddedFile("FACTUR-X.XML"));
        Assert.Equal("factur-x.xml", invoice.FileName);
        Assert.Equal("text/xml", invoice.MimeType);
        Assert.Equal("Factur-X/ZUGFeRD invoice", invoice.Description);
        Assert.Equal(PdfFileRelationship.Alternative, invoice.Relationship);
        Assert.True(invoice.IsAssociatedWithDocument);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), invoice.CreationDate);
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), invoice.ModificationDate);
        var xml = invoice.GetData();
        Assert.Equal(invoice.Size, xml.Length);
        var text = Encoding.UTF8.GetString(xml);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"?>", text, StringComparison.Ordinal);
        Assert.Contains("RE-2026-0042", text, StringComparison.Ordinal);
        Assert.Equal("factur-x.xml (text/xml)", invoice.ToString());

        var notes = files[0];
        Assert.Equal("Hinweise ü.txt", notes.FileName);
        Assert.Null(notes.MimeType);
        Assert.Equal(PdfFileRelationship.Unspecified, notes.Relationship);
        Assert.False(notes.IsAssociatedWithDocument);
        Assert.Equal("Zahlbar innerhalb von 14 Tagen – Grüße", Encoding.UTF8.GetString(notes.GetData()));
        Assert.Null(pdf.GetEmbeddedFile("missing.xml"));
    }

    [Fact]
    public async Task DocumentsWithoutAttachmentsHaveNone()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("basic.pdf"));
        Assert.Empty(pdf.EmbeddedFiles);
        Assert.Null(pdf.GetEmbeddedFile("factur-x.xml"));
        Assert.Throws<ArgumentNullException>(() => pdf.GetEmbeddedFile(null!));
    }

    [Fact]
    public void NameTreeKidsAssociatedFilesAndDamage()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles 20 0 R >> /AF [30 0 R 40 0 R (str) 50 0 R] >>");
        pdf.Add(20, "<< /Kids [21 0 R 22 0 R 20 0 R] >>");
        pdf.Add(21, "<< /Limits [(a) (b)] /Names [(a.xml) 30 0 R (no-data) 31 0 R (b) 7 (dup) 30 0 R] /Kids [20 0 R] >>");
        pdf.Add(22, "<< /Names [(c) 32 0 R (d) 33 0 R] >>");
        pdf.Add(30, "<< /Type /Filespec /F (a.xml) /UF <FEFF0061002E0078006D006C> /EF << /F 60 0 R >> /AFRelationship /Data >>");
        pdf.Add(31, "<< /Type /Filespec /F (external.pdf) >>");
        pdf.Add(32, "<< /Type /Filespec /F (../../etc/passwd) /EF << /F 61 0 R >> /AFRelationship /Bogus >>");
        pdf.Add(33, "<< /Type /Filespec /UF (C:\\\\Temp\\\\..) /EF << /UF 62 0 R /F 61 0 R >> >>");
        pdf.Add(40, "<< /Type /Filespec /F (only-af.json) /EF << /F 63 0 R >> /AFRelationship /Source >>");
        pdf.Add(50, "<< /Type /Filespec /F (bad\u0001name.txt) /EF << /F 64 0 R >> /AFRelationship /Schema >>");
        pdf.AddStream(60, "/Type /EmbeddedFile /Subtype /application#2Fxml /Params << /Size -3 /CheckSum <00FF> >>", TestPdf.Ascii("<a/>"), deflate: true);
        pdf.AddStream(61, "/Type /EmbeddedFile", TestPdf.Ascii("secret"));
        pdf.AddStream(62, "", TestPdf.Ascii("unicode"));
        pdf.AddStream(63, "/Type /EmbeddedFile /Subtype /application#2Fjson", TestPdf.Ascii("{}"));
        pdf.AddStream(64, "/Type /EmbeddedFile", TestPdf.Ascii("s"));
        using var doc = PdfDocument.Open(pdf.Build());

        var files = doc.EmbeddedFiles;
        Assert.Equal(["a.xml", "c", "d", null, null], files.Select(f => f.Name));
        Assert.Equal(["a.xml", "passwd", "", "only-af.json", "bad_name.txt"], files.Select(f => f.FileName));
        Assert.Equal([PdfFileRelationship.Data, PdfFileRelationship.Unspecified, PdfFileRelationship.Unspecified, PdfFileRelationship.Source, PdfFileRelationship.Schema], files.Select(f => f.Relationship));
        Assert.Equal([true, false, false, true, true], files.Select(f => f.IsAssociatedWithDocument));

        Assert.Equal("application/xml", files[0].MimeType);
        Assert.Null(files[0].Size);
        Assert.Equal([0x00, 0xFF], files[0].Checksum);
        Assert.Equal("<a/>", Encoding.ASCII.GetString(files[0].GetData()));
        Assert.Equal("unicode", Encoding.ASCII.GetString(files[2].GetData()));
        Assert.Same(files[2].Stream, doc.GetObject(62));
        Assert.Equal("{}", Encoding.ASCII.GetString(doc.GetEmbeddedFile("only-af.json")!.GetData()));
        Assert.Same(files[1], doc.GetEmbeddedFile("passwd"));
        Assert.Same(files[1], doc.GetEmbeddedFile("c"));
        Assert.Equal("passwd", files[1].ToString());
    }

    [Fact]
    public void EmbeddedFilesEncryptedWithoutTheDocumentNeedThePassword()
    {
        var pdf = TestPdf.WithPages("BT /F1 12 Tf 72 700 Td (visible) Tj ET");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(x.txt) 30 0 R] >> >> >>");
        pdf.Add(30, "<< /Type /Filespec /F (x.txt) /EF << /F 31 0 R >> >>");
        pdf.AddStream(31, "/Type /EmbeddedFile", TestPdf.Ascii("ciphertext"));
        var block = new string('0', 64);
        pdf.Add(40, $"<< /Filter /Standard /V 4 /R 4 /Length 128 /P -4 /O <{block}> /U <{block}> " +
            "/CF << /StdCF << /CFM /AESV2 /Length 16 >> >> /StmF /Identity /StrF /Identity /EFF /StdCF >>");
        pdf.Trailer = $"/Encrypt 40 0 R /ID [<{block[..32]}> <{block[..32]}>]";
        using var doc = PdfDocument.Open(pdf.Build());

        Assert.True(doc.IsEncrypted);
        Assert.Equal("visible", doc.Pages[0].ExtractText());
        var file = Assert.Single(doc.EmbeddedFiles);
        Assert.Throws<PdfEncryptedException>(() => file.GetData());
    }

    [Theory]
    [InlineData("attachments.pdf")]
    [InlineData("encrypted-attachments.pdf")]
    public async Task FindsTheInvoiceDeclaredInXmp(string file)
    {
        using var pdf = await PdfDocument.OpenAsync(Path(file));
        var invoice = pdf.ElectronicInvoice!;
        Assert.Equal(PdfInvoiceStandard.FacturX, invoice.Standard);
        Assert.True(invoice.IsDeclaredInMetadata);
        Assert.Equal("factur-x.xml", invoice.DocumentFileName);
        Assert.Equal("INVOICE", invoice.DocumentType);
        Assert.Equal("1.0", invoice.Version);
        Assert.Equal("EN 16931", invoice.ConformanceLevel);
        Assert.Same(pdf.GetEmbeddedFile("factur-x.xml"), invoice.File);
        Assert.Contains("RE-2026-0042", Encoding.UTF8.GetString(invoice.File!.GetData()), StringComparison.Ordinal);
        Assert.Equal("FacturX EN 16931 factur-x.xml", invoice.ToString());
    }

    [Fact]
    public async Task DocumentsWithoutInvoiceHaveNone()
    {
        using var pdf = await PdfDocument.OpenAsync(Path("basic.pdf"));
        Assert.Null(pdf.ElectronicInvoice);
    }

    [Fact]
    public void Zugferd1DeclaredInAttributes()
    {
        var xmp = """
            <?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:zf="urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#"
              zf:DocumentType="INVOICE" zf:DocumentFileName="ZUGFeRD-invoice.xml" zf:Version="1.0" zf:ConformanceLevel="COMFORT"/>
            <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">
              <fx:DocumentFileName>ignored.xml</fx:DocumentFileName>
            </rdf:Description>
            </rdf:RDF></x:xmpmeta><?xpacket end="w"?>
            """;
        using var doc = PdfDocument.Open(WithInvoice(xmp, "ZUGFeRD-invoice.xml"));
        var invoice = doc.ElectronicInvoice!;
        Assert.Equal(PdfInvoiceStandard.Zugferd1, invoice.Standard);
        Assert.Equal("ZUGFeRD-invoice.xml", invoice.DocumentFileName);
        Assert.Equal("COMFORT", invoice.ConformanceLevel);
        Assert.Equal("ZUGFeRD-invoice.xml", invoice.File!.FileName);
    }

    [Fact]
    public void XRechnungWithNestedAndEmptyProperties()
    {
        var xmp = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:zf="urn:zugferd:pdfa:CrossIndustryDocument:invoice:2p0#">
              <zf:Other><rdf:Seq><rdf:li>x</rdf:li></rdf:Seq></zf:Other>
              <zf:DocumentType/>
              <zf:Version>  </zf:Version>
              <zf:DocumentFileName>xrechnung.xml</zf:DocumentFileName><zf:ConformanceLevel>XRECHNUNG</zf:ConformanceLevel>
            </rdf:Description></rdf:RDF></x:xmpmeta>
            """;
        using var doc = PdfDocument.Open(WithInvoice(xmp, "xrechnung.xml"));
        var invoice = doc.ElectronicInvoice!;
        Assert.Equal(PdfInvoiceStandard.Zugferd20, invoice.Standard);
        Assert.Equal("xrechnung.xml", invoice.DocumentFileName);
        Assert.Equal("XRECHNUNG", invoice.ConformanceLevel);
        Assert.Null(invoice.DocumentType);
        Assert.Null(invoice.Version);
        Assert.NotNull(invoice.File);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"aaaa\">]><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">&a;</x:xmpmeta>")]
    [InlineData("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><unclosed>")]
    [InlineData("not xml at all")]
    public void FallsBackToTheUsualFileName(string? xmp)
    {
        using var doc = PdfDocument.Open(WithInvoice(xmp, "zugferd-invoice.xml"));
        var invoice = doc.ElectronicInvoice!;
        Assert.Equal(PdfInvoiceStandard.Unknown, invoice.Standard);
        Assert.False(invoice.IsDeclaredInMetadata);
        Assert.Null(invoice.DocumentFileName);
        Assert.Equal("zugferd-invoice.xml", invoice.File!.FileName);
        Assert.Equal("Unknown zugferd-invoice.xml", invoice.ToString());
    }

    [Fact]
    public void DeclaredFileThatIsMissing()
    {
        var xmp = """<x:xmpmeta xmlns:x="adobe:ns:meta/" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#"><fx:DocumentFileName>factur-x.xml</fx:DocumentFileName></x:xmpmeta>""";
        using var doc = PdfDocument.Open(WithInvoice(xmp, "other.xml"));
        var invoice = doc.ElectronicInvoice!;
        Assert.Equal(PdfInvoiceStandard.FacturX, invoice.Standard);
        Assert.Null(invoice.File);
        Assert.Equal("FacturX factur-x.xml", invoice.ToString());

        using var empty = PdfDocument.Open(WithInvoice(null, "other.xml"));
        Assert.Null(empty.ElectronicInvoice);
    }

    [Fact]
    public void BrokenMetadataStreamIsIgnored()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /Metadata 30 0 R >>");
        pdf.AddStream(30, "/Type /Metadata /Filter /FlateDecode", [1, 2, 3, 4, 5]);
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Null(doc.ElectronicInvoice);
    }

    private static byte[] WithInvoice(string? xmp, string fileName)
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(1, $"<< /Type /Catalog /Pages 2 0 R {(xmp is null ? "" : "/Metadata 30 0 R")} /Names << /EmbeddedFiles << /Names [({fileName}) 31 0 R] >> >> >>");
        if (xmp is not null)
        {
            pdf.AddStream(30, "/Type /Metadata /Subtype /XML", Encoding.UTF8.GetBytes(xmp));
        }

        pdf.Add(31, $"<< /Type /Filespec /F ({fileName}) /EF << /F 32 0 R >> >>");
        pdf.AddStream(32, "/Type /EmbeddedFile", TestPdf.Ascii("<Invoice/>"));
        return pdf.Build();
    }
}
