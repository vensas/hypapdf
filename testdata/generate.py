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


def encrypt(data, algorithm, user, owner):
    reader = PdfReader(io.BytesIO(data))
    writer = PdfWriter(clone_from=reader)
    writer.encrypt(user_password=user, owner_password=owner, algorithm=algorithm)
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


def main():
    files = {
        "basic.pdf": basic(),
        "rotated.pdf": rotated(),
        "many-pages.pdf": many_pages(),
        "form-xobject.pdf": form_xobject(),
    }
    if len(sys.argv) > 1:
        files["truetype.pdf"] = truetype(sys.argv[1])
        files["dejavu-subset.ttf"], files["dejavu-subset-post.ttf"] = font_subsets(sys.argv[1])
    plain = files["basic.pdf"]
    for name, algorithm in [("rc4-40", "RC4-40"), ("rc4-128", "RC4-128"), ("aes-128", "AES-128"), ("aes-256", "AES-256"), ("aes-256-r5", "AES-256-R5")]:
        files[f"encrypted-{name}.pdf"] = encrypt(plain, algorithm, "", "owner-secret")
        files[f"encrypted-{name}-password.pdf"] = encrypt(plain, algorithm, "user-secret", "owner-secret")
    files["compressed.pdf"] = object_streams(plain)
    for name, data in files.items():
        (HERE / name).write_bytes(data)
        print(f"{name}: {len(data)} bytes")


if __name__ == "__main__":
    main()
