"""Generates the test PDFs in this directory with independent tools (ReportLab and pypdf).

    python3 -m venv venv && venv/bin/pip install reportlab pypdf cryptography fonttools
    venv/bin/python generate.py path/to/DejaVuSans.ttf

The output is deterministic apart from the random encryption salts.
"""

import io
import sys
from pathlib import Path

from pypdf import PdfReader, PdfWriter
from reportlab.lib.pagesizes import A4, letter
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas

HERE = Path(__file__).parent


def make_canvas(buffer, size=letter, compress=1):
    c = canvas.Canvas(buffer, pagesize=size, pageCompression=compress, invariant=1)
    c.setTitle("Hypapdf test document")
    c.setAuthor("Hypapdf contributors")
    c.setSubject("Text extraction")
    c.setCreator("generate.py")
    return c


def basic():
    buf = io.BytesIO()
    c = make_canvas(buf)
    c.setFont("Helvetica", 12)
    c.drawString(72, 720, "Hello, World! This is page one.")
    c.setFont("Times-Bold", 18)
    c.drawString(72, 690, "Bold heading")
    c.setFont("Courier", 10)
    c.drawString(72, 670, "monospace text 12345")
    c.setFont("Helvetica", 12)
    c.drawString(72, 650, "Accents: café naïve über été € 5")
    c.showPage()
    c.setFont("Helvetica-Oblique", 12)
    c.drawString(72, 720, "Second page, line one.")
    c.drawString(72, 700, "Second page, line two.")
    c.showPage()
    c.save()
    return buf.getvalue()


def rotated():
    buf = io.BytesIO()
    c = make_canvas(buf, size=A4)
    c.setFont("Helvetica", 14)
    c.saveState()
    c.translate(300, 400)
    c.rotate(90)
    c.drawString(0, 0, "Rotated text upwards")
    c.restoreState()
    c.showPage()
    c.save()
    reader = PdfReader(io.BytesIO(buf.getvalue()))
    writer = PdfWriter()
    for page in reader.pages:
        page.rotate(90)
        writer.add_page(page)
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def truetype(font_path):
    pdfmetrics.registerFont(TTFont("DejaVu", font_path))
    buf = io.BytesIO()
    c = make_canvas(buf)
    c.setFont("DejaVu", 12)
    c.drawString(72, 720, "Grüße aus Köln – Ελληνικά – Кириллица")
    c.drawString(72, 700, "Ligature-free text: office fly")
    c.showPage()
    c.save()
    return buf.getvalue()


def many_pages(count=50):
    buf = io.BytesIO()
    c = make_canvas(buf)
    for n in range(1, count + 1):
        c.setFont("Helvetica", 11)
        y = 740
        for line in range(40):
            c.drawString(72, y, f"Page {n} line {line + 1}: the quick brown fox jumps over the lazy dog.")
            y -= 16
        c.showPage()
    c.save()
    return buf.getvalue()


def form_xobject():
    buf = io.BytesIO()
    c = make_canvas(buf)
    c.beginForm("header")
    c.setFont("Helvetica-Bold", 10)
    c.drawString(72, 760, "Header from a form XObject")
    c.endForm()
    for n in (1, 2):
        c.doForm("header")
        c.setFont("Helvetica", 12)
        c.drawString(72, 700, f"Body of page {n}")
        c.showPage()
    c.save()
    return buf.getvalue()


def form():
    """An AcroForm made by ReportLab, then filled in by pypdf."""
    buf = io.BytesIO()
    c = make_canvas(buf)
    form = c.acroForm
    c.setFont("Helvetica", 12)
    c.drawString(72, 740, "Application")
    form.textfield(name="name", tooltip="Full name", x=72, y=690, width=200, height=20, value="")
    form.textfield(name="comments", x=72, y=600, width=300, height=60, fieldFlags="multiline", value="")
    form.checkbox(name="subscribe", x=72, y=560, size=14, checked=False, buttonStyle="check")
    form.checkbox(name="terms", x=72, y=540, size=14, checked=True, buttonStyle="check")
    form.radio(name="size", value="small", selected=False, x=72, y=500, size=14)
    form.radio(name="size", value="large", selected=False, x=100, y=500, size=14)
    form.choice(name="country", options=[("Germany", "DE"), ("France", "FR")], value="DE", x=72, y=460, width=120, height=20)
    form.listbox(name="colors", options=["red", "green", "blue"], value=["green"], x=72, y=380, width=120, height=60, fieldFlags="multiSelect")
    c.showPage()
    c.drawString(72, 740, "Second page")
    form.textfield(name="signature_date", x=72, y=700, width=120, height=20, value="2026-12-02", fieldFlags="readOnly")
    c.showPage()
    c.save()
    reader = PdfReader(io.BytesIO(buf.getvalue()))
    writer = PdfWriter(clone_from=reader)
    writer.update_page_form_field_values(writer.pages[0], {"name": "Erika Mustermann", "comments": "Line one\nLine two", "size": "/large"}, auto_regenerate=False)
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def images():
    """A JPEG, an RGB and a gray image drawn as XObjects, and a small inline image."""
    from PIL import Image
    from reportlab.lib.utils import ImageReader

    rgb = Image.new("RGB", (4, 3))
    rgb.putdata([(255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255)] * 3)
    gray = Image.new("L", (2, 2))
    gray.putdata([0, 85, 170, 255])
    photo = Image.new("RGB", (16, 8), (200, 100, 50))
    jpeg = io.BytesIO()
    photo.save(jpeg, "JPEG", quality=90)
    jpeg.seek(0)
    buf = io.BytesIO()
    c = make_canvas(buf)
    c.drawImage(ImageReader(rgb), 72, 600, width=40, height=30)
    c.drawImage(ImageReader(gray), 200, 600, width=20, height=20)
    c.drawImage(ImageReader(jpeg), 300, 600, width=160, height=80)
    c.drawInlineImage(gray, 72, 500, width=10, height=10)
    c.showPage()
    c.save()
    return buf.getvalue()


def navigation():
    """Three pages with nested bookmarks, a URL link and links to named destinations."""
    buf = io.BytesIO()
    c = make_canvas(buf)
    for n, title in enumerate(["Introduction", "Methods", "Results"], start=1):
        c.bookmarkPage(f"p{n}", fit="XYZ", left=0, top=792)
        c.addOutlineEntry(title, f"p{n}", level=0, closed=n == 2)
        c.setFont("Helvetica", 14)
        c.drawString(72, 720, title)
        if n == 2:
            c.bookmarkPage("methods-detail", fit="FitH", top=500)
            c.addOutlineEntry("Details", "methods-detail", level=1)
        if n == 1:
            c.drawString(72, 690, "See results")
            c.linkAbsolute("See results", "p3", Rect=(72, 685, 200, 705))
            c.drawString(72, 660, "Website")
            c.linkURL("https://example.org/hypapdf", (72, 655, 200, 675), relative=0)
        c.showPage()
    c.save()
    return buf.getvalue()


INVOICE_XML = b"""<?xml version="1.0" encoding="UTF-8"?>
<rsm:CrossIndustryInvoice xmlns:rsm="urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100">
  <rsm:ExchangedDocument><ram:ID xmlns:ram="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100">RE-2026-0042</ram:ID></rsm:ExchangedDocument>
</rsm:CrossIndustryInvoice>
"""

FACTURX_XMP = """<?xpacket begin="\ufeff" id="W5M0MpCehiHzreSzNTczkc9d"?>
<x:xmpmeta xmlns:x="adobe:ns:meta/">
 <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
  <rdf:Description rdf:about="" xmlns:pdfaid="http://www.aiim.org/pdfa/ns/id/" pdfaid:part="3" pdfaid:conformance="B"/>
  <rdf:Description rdf:about=""
    xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/"
    xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#"
    xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#">
   <pdfaExtension:schemas>
    <rdf:Bag>
     <rdf:li rdf:parseType="Resource">
      <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
      <pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>
      <pdfaSchema:prefix>fx</pdfaSchema:prefix>
      <pdfaSchema:property>
       <rdf:Seq>
        <rdf:li rdf:parseType="Resource">
         <pdfaProperty:name>DocumentFileName</pdfaProperty:name>
         <pdfaProperty:valueType>Text</pdfaProperty:valueType>
         <pdfaProperty:category>external</pdfaProperty:category>
         <pdfaProperty:description>The name of the embedded XML document</pdfaProperty:description>
        </rdf:li>
       </rdf:Seq>
      </pdfaSchema:property>
     </rdf:li>
    </rdf:Bag>
   </pdfaExtension:schemas>
  </rdf:Description>
  <rdf:Description rdf:about="" xmlns:fx="urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#">
   <fx:DocumentType>INVOICE</fx:DocumentType>
   <fx:DocumentFileName>factur-x.xml</fx:DocumentFileName>
   <fx:Version>1.0</fx:Version>
   <fx:ConformanceLevel>EN 16931</fx:ConformanceLevel>
  </rdf:Description>
 </rdf:RDF>
</x:xmpmeta>
<?xpacket end="w"?>""".encode("utf-8")


def attachments():
    """An invoice with a ZUGFeRD/Factur-X XML attachment (associated with the catalog, as PDF/A-3 requires) and a plain one."""
    from datetime import datetime, timezone

    from pypdf.generic import ArrayObject, NameObject, NumberObject, StreamObject, TextStringObject

    buf = io.BytesIO()
    c = make_canvas(buf)
    c.setFont("Helvetica", 12)
    c.drawString(72, 720, "Invoice RE-2026-0042")
    c.showPage()
    c.save()
    writer = PdfWriter(clone_from=PdfReader(io.BytesIO(buf.getvalue())))
    writer.pages[0].compress_content_streams()
    invoice = writer.add_attachment("factur-x.xml", INVOICE_XML)
    invoice.subtype = NameObject("/text/xml")
    invoice.description = TextStringObject("Factur-X/ZUGFeRD invoice")
    invoice.associated_file_relationship = NameObject("/Alternative")
    invoice.size = NumberObject(len(INVOICE_XML))
    invoice.creation_date = datetime(2026, 12, 1, 9, 30, tzinfo=timezone.utc)
    invoice.modification_date = datetime(2026, 12, 2, 10, 0, tzinfo=timezone.utc)
    notes = "Zahlbar innerhalb von 14 Tagen – Grüße".encode("utf-8")
    writer.add_attachment("Hinweise ü.txt", notes)
    xmp = StreamObject()
    xmp.set_data(FACTURX_XMP)
    xmp[NameObject("/Type")] = NameObject("/Metadata")
    xmp[NameObject("/Subtype")] = NameObject("/XML")
    writer.root_object[NameObject("/Metadata")] = writer._add_object(xmp)
    names = writer.root_object["/Names"]["/EmbeddedFiles"]["/Names"]
    spec = names[names.index("factur-x.xml") + 1]
    writer.root_object[NameObject("/AF")] = ArrayObject([spec])
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def page_attachments():
    """Files attached to pages through file attachment annotations, next to a link and an external file reference."""
    from pypdf.generic import (
        ArrayObject,
        DecodedStreamObject,
        DictionaryObject,
        FloatObject,
        NameObject,
        NumberObject,
        TextStringObject,
    )

    buf = io.BytesIO()
    c = make_canvas(buf)
    c.setFont("Helvetica", 12)
    c.drawString(72, 720, "Quarterly report with the figures attached")
    c.showPage()
    c.setFont("Helvetica", 12)
    c.drawString(72, 720, "Notes on the second page")
    c.linkURL("https://example.com/", (72, 700, 200, 714))
    c.showPage()
    c.save()
    writer = PdfWriter(clone_from=PdfReader(io.BytesIO(buf.getvalue())))

    def rect(*values):
        return ArrayObject([FloatObject(v) for v in values])

    def attach(page, file_name, data, bounds, contents, extra):
        stream = DecodedStreamObject()
        stream.set_data(data)
        stream[NameObject("/Type")] = NameObject("/EmbeddedFile")
        for key, value in extra.items():
            stream[NameObject(key)] = value
        stream = stream.flate_encode()
        spec = DictionaryObject({
            NameObject("/Type"): NameObject("/Filespec"),
            NameObject("/F"): TextStringObject(file_name),
            NameObject("/UF"): TextStringObject(file_name),
            NameObject("/EF"): DictionaryObject({NameObject("/F"): writer._add_object(stream)}),
        })
        add_annotation(page, bounds, contents, writer._add_object(spec))

    def add_annotation(page, bounds, contents, spec):
        annotation = DictionaryObject({
            NameObject("/Type"): NameObject("/Annot"),
            NameObject("/Subtype"): NameObject("/FileAttachment"),
            NameObject("/Rect"): bounds,
            NameObject("/Contents"): TextStringObject(contents),
            NameObject("/Name"): NameObject("/Paperclip"),
            NameObject("/FS"): spec,
        })
        page = writer.pages[page]
        annots = page.get("/Annots")
        if annots is None:
            annots = ArrayObject()
            page[NameObject("/Annots")] = annots
        annots.append(writer._add_object(annotation))

    figures = b"quarter,revenue\nQ1,120\nQ2,135\n"
    attach(0, "figures.csv", figures, rect(500, 700, 520, 724), "Quarterly figures", {
        "/Subtype": NameObject("/text/csv"),
        "/Params": DictionaryObject({
            NameObject("/Size"): NumberObject(len(figures)),
            NameObject("/CreationDate"): TextStringObject("D:20261201093000Z"),
        }),
    })
    attach(1, "Anhänge/Notiz ü.txt", "Notiz zur zweiten Seite".encode("utf-8"), rect(300, 650, 320, 674), "Notiz", {})
    external = DictionaryObject({
        NameObject("/Type"): NameObject("/Filespec"),
        NameObject("/F"): TextStringObject("external.pdf"),
    })
    add_annotation(1, rect(300, 600, 320, 624), "External file", writer._add_object(external))
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def encrypt(data, algorithm, user, owner, embedded_file_filter=None):
    reader = PdfReader(io.BytesIO(data))
    writer = PdfWriter(clone_from=reader)
    writer.encrypt(user_password=user, owner_password=owner, algorithm=algorithm)
    if embedded_file_filter:
        from pypdf.generic import NameObject

        writer._encrypt_entry[NameObject("/EFF")] = NameObject(embedded_file_filter)
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def object_streams(data):
    reader = PdfReader(io.BytesIO(data))
    writer = PdfWriter(clone_from=reader)
    writer.compress_identical_objects()
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def font_subsets(font_path):
    """Small DejaVu Sans subsets: one with a Unicode cmap, one with only post-table glyph names."""
    from fontTools import subset
    from fontTools.ttLib import TTFont as FTFont

    options = subset.Options()
    options.glyph_names = True
    options.notdef_outline = True
    options.name_IDs = []
    font = FTFont(font_path)
    subsetter = subset.Subsetter(options)
    subsetter.populate(text="GKüß Hello")
    subsetter.subset(font)
    with_cmap = io.BytesIO()
    font.save(with_cmap)
    del font["cmap"]
    names_only = io.BytesIO()
    font.save(names_only)
    return with_cmap.getvalue(), names_only.getvalue()


def tagged():
    """A tagged PDF written by hand (ReportLab does not tag): drawing order differs from the structure order."""
    form = b"/P <</MCID 0>> BDC BT /F1 10 Tf 72 300 Td (Text inside a form) Tj ET EMC"
    content = (
        b"/Artifact <</Type /Pagination /Subtype /Header>> BDC BT /F1 8 Tf 72 760 Td (Running header) Tj ET EMC\n"
        b"/P <</MCID 2>> BDC BT /F1 10 Tf 72 600 Td (Second paragraph, drawn first.) Tj ET EMC\n"
        b"/H1 <</MCID 0>> BDC BT /F1 16 Tf 72 700 Td (Tagged heading) Tj ET EMC\n"
        b"/P /MC1 BDC BT /F1 10 Tf 72 660 Td (First paragraph with ) Tj ET EMC\n"
        b"/Span <</MCID 3>> BDC BT /F1 10 Tf 172 660 Td (a span.) Tj ET EMC\n"
        b"/TD <</MCID 5>> BDC BT /F1 10 Tf 72 500 Td (Monday) Tj ET EMC\n"
        b"/TD <</MCID 6>> BDC BT /F1 10 Tf 72 488 Td (Tuesday) Tj ET EMC\n"
        b"/TD <</MCID 7>> BDC BT /F1 10 Tf 200 500 Td (23) Tj ET EMC\n"
        b"/TD <</MCID 8>> BDC BT /F1 10 Tf 200 488 Td (28) Tj ET EMC\n"
        b"/Fm1 Do\n"
        b"/Artifact BMC BT /F1 8 Tf 300 40 Td (Page 1) Tj ET EMC"
    )
    objects = {
        1: b"<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 20 0 R /MarkInfo << /Marked true >> >>",
        2: b"<< /Type /Pages /Kids [10 0 R] /Count 1 /MediaBox [0 0 612 792] >>",
        3: b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        10: b"<< /Type /Page /Parent 2 0 R /Contents 11 0 R /StructParents 0 /Resources << /Font << /F1 3 0 R >> "
            b"/Properties << /MC1 << /MCID 1 >> >> /XObject << /Fm1 12 0 R >> >> >>",
        11: (b"<< >>", content),
        12: (b"<< /Type /XObject /Subtype /Form /BBox [0 0 612 792] /StructParents 1 /Resources << /Font << /F1 3 0 R >> >> >>", form),
        20: b"<< /Type /StructTreeRoot /K 21 0 R /RoleMap << /Heading /H1 >> /ParentTreeNextKey 2 >>",
        21: b"<< /Type /StructElem /S /Document /P 20 0 R /Pg 10 0 R /K [22 0 R 23 0 R 24 0 R 25 0 R 30 0 R] >>",
        22: b"<< /Type /StructElem /S /Heading /P 21 0 R /K 0 >>",
        23: b"<< /Type /StructElem /S /P /P 21 0 R /K [<< /Type /MCR /MCID 1 >> 26 0 R] >>",
        26: b"<< /Type /StructElem /S /Span /P 23 0 R /K 3 >>",
        24: b"<< /Type /StructElem /S /P /P 21 0 R /K 2 >>",
        25: b"<< /Type /StructElem /S /Table /P 21 0 R /K [27 0 R 28 0 R] >>",
        27: b"<< /Type /StructElem /S /TR /P 25 0 R /K [31 0 R 32 0 R] >>",
        28: b"<< /Type /StructElem /S /TR /P 25 0 R /K [33 0 R 34 0 R] >>",
        31: b"<< /Type /StructElem /S /TD /P 27 0 R /K 5 >>",
        32: b"<< /Type /StructElem /S /TD /P 27 0 R /K 7 >>",
        33: b"<< /Type /StructElem /S /TD /P 28 0 R /K 6 >>",
        34: b"<< /Type /StructElem /S /TD /P 28 0 R /K 8 >>",
        30: b"<< /Type /StructElem /S /P /P 21 0 R /K << /Type /MCR /Stm 12 0 R /MCID 0 >> >>",
    }
    out = io.BytesIO()
    out.write(b"%PDF-1.7\n%\xe2\xe3\xcf\xd3\n")
    offsets = {}
    for number in sorted(objects):
        offsets[number] = out.tell()
        body = objects[number]
        if isinstance(body, tuple):
            head, data = body
            body = head[:-2] + b" /Length %d >>\nstream\n" % len(data) + data + b"\nendstream"
        out.write(b"%d 0 obj\n" % number + body + b"\nendobj\n")
    size = max(objects) + 1
    xref = out.tell()
    out.write(b"xref\n0 %d\n0000000000 65535 f \n" % size)
    for number in range(1, size):
        out.write(b"%010d 00000 n \n" % offsets[number] if number in offsets else b"0000000000 65535 f \n")
    out.write(b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (size, xref))
    return out.getvalue()


def main():
    files = {
        "basic.pdf": basic(),
        "rotated.pdf": rotated(),
        "many-pages.pdf": many_pages(),
        "form-xobject.pdf": form_xobject(),
        "acroform.pdf": form(),
        "images.pdf": images(),
        "navigation.pdf": navigation(),
        "attachments.pdf": attachments(),
        "page-attachments.pdf": page_attachments(),
        "tagged.pdf": tagged(),
    }
    if len(sys.argv) > 1:
        files["truetype.pdf"] = truetype(sys.argv[1])
        files["dejavu-subset.ttf"], files["dejavu-subset-post.ttf"] = font_subsets(sys.argv[1])
    plain = files["basic.pdf"]
    for name, algorithm in [("rc4-40", "RC4-40"), ("rc4-128", "RC4-128"), ("aes-128", "AES-128"), ("aes-256", "AES-256"), ("aes-256-r5", "AES-256-R5")]:
        files[f"encrypted-{name}.pdf"] = encrypt(plain, algorithm, "", "owner-secret")
        files[f"encrypted-{name}-password.pdf"] = encrypt(plain, algorithm, "user-secret", "owner-secret")
    files["encrypted-attachments.pdf"] = encrypt(files["attachments.pdf"], "AES-128", "", "owner-secret", "/StdCF")
    files["encrypted-page-attachments.pdf"] = encrypt(files["page-attachments.pdf"], "AES-128", "", "owner-secret", "/StdCF")
    files["compressed.pdf"] = object_streams(plain)
    for name, data in files.items():
        (HERE / name).write_bytes(data)
        print(f"{name}: {len(data)} bytes")


if __name__ == "__main__":
    main()
