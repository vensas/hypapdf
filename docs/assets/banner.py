"""Generates the README banner (banner.svg) and the package icon (icon.svg, and icon.png if Pillow is installed).

    python3 docs/assets/banner.py docs/assets

The banner is a PDF page in a dark viewer (title, text, an image, form fields and a link) around which red detection
boxes appear one after another; the icon is a pixel page in the spirit of Hypaxel's banner. The accent is red.
"""

import os
import sys

C, COLS, ROWS = 20, 48, 14
W, H = C * COLS, C * ROWS
FONT = {
    "H": ["10001", "10001", "10001", "11111", "10001", "10001", "10001"],
    "Y": ["10001", "10001", "01010", "00100", "00100", "00100", "00100"],
    "P": ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
    "A": ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
    "D": ["11110", "10001", "10001", "10001", "10001", "10001", "11110"],
    "F": ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
}
BG, HEAD, LINE, LABEL = "#140b0c", "#21110f", "#3a1d1c", "#8a5a57"
WHITE, WHITE_HI = "#f3e9e7", "#ffffff"
RED, RED_HI, RED_LO = "#ef4444", "#fca5a5", "#b91c1c"
FOLD = "#6b3330"


DARK, PAPER, FOLD_SHADE, PAPER_LINE = "#1a0f10", "#f7f1ef", "#dcc9c5", "#c9b3af"
TITLE, BODY, MUTED, BAR = "#2a1614", "#6b524f", "#9a7f7b", "#ddcdca"


def banner():
    """A PDF page in a dark viewer: a typeset title, text, an image, form fields and a link, around which red
    detection boxes appear one after another, as Hypapdf extracts them."""
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}" role="img" '
         'aria-label="Hypapdf: fast, dependency-free PDF reading for .NET">']
    o.append("""<style>
.serif{font-family:Georgia,'Times New Roman',serif}
.sans{font-family:-apple-system,'Segoe UI',Helvetica,Arial,sans-serif}
.mono{font-family:ui-monospace,SFMono-Regular,Menlo,Consolas,monospace}
.d{animation:d 7s ease-out infinite;opacity:0}
.sel{animation:d 7s ease-out infinite;opacity:0}
@keyframes d{0%{opacity:0}4%{opacity:1}78%{opacity:1}86%{opacity:0}100%{opacity:0}}
@media (prefers-reduced-motion:reduce){.d,.sel{animation:none;opacity:1}}
</style>""")
    o.append(f'<rect width="{W}" height="{H}" fill="{DARK}"/>')

    # The page, its shadow and the folded corner.
    x0, y0, x1, y1, fold = 60, 18, 900, 268, 28
    o.append(f'<rect x="{x0+6}" y="{y0+7}" width="{x1-x0}" height="{y1-y0}" fill="#000" opacity=".35"/>')
    o.append(f'<path d="M{x0},{y0} H{x1-fold} L{x1},{y0+fold} V{y1} H{x0} Z" fill="{PAPER}"/>')
    o.append(f'<path d="M{x1-fold},{y0} V{y0+fold} H{x1} Z" fill="{FOLD_SHADE}"/>')

    # Header and footer.
    o.append(f'<text class="mono" x="96" y="44" font-size="11" fill="{MUTED}">%PDF-1.7</text>')
    o.append(f'<text class="sans" x="844" y="44" font-size="11" fill="{MUTED}" text-anchor="end">Hypapdf for .NET</text>')
    o.append(f'<rect x="96" y="246" width="768" height="1" fill="{PAPER_LINE}"/>')
    o.append(f'<text class="sans" x="480" y="261" font-size="10" fill="{MUTED}" text-anchor="middle">1</text>')

    # Title, subtitle and body text.
    o.append(f'<text class="serif" x="96" y="110" font-size="58" font-weight="700" fill="{TITLE}">Hypa<tspan fill="{RED}">pdf</tspan></text>')
    o.append(f'<text class="sans" x="98" y="142" font-size="17" fill="{BODY}">Fast, dependency-free PDF reading for .NET</text>')
    lines = [(176, 352), (192, 330), (208, 346), (224, 236)]
    for i, (y, w) in enumerate(lines):
        o.append(f'<rect x="98" y="{y}" width="{w}" height="7" rx="1" fill="{BAR}"/>')
        o.append(f'<rect class="sel" x="96" y="{y-3}" width="{w+4}" height="13" fill="{RED}" opacity=".25" style="animation-delay:{1.0 + i*0.18:.2f}s;fill-opacity:.28"/>')

    # An image, form fields and a link in the right column.
    o.append(f'<rect x="512" y="70" width="150" height="96" fill="#efe3e0" stroke="{PAPER_LINE}"/>')
    o.append(f'<circle cx="632" cy="92" r="10" fill="{RED_HI}"/>')
    o.append(f'<path d="M512,166 L556,116 L586,146 L606,128 L662,166 Z" fill="{RED}" opacity=".85"/>')
    o.append(f'<path d="M512,166 L556,116 L578,141 L540,166 Z" fill="{RED_LO}"/>')
    o.append(f'<text class="sans" x="700" y="80" font-size="10" fill="{MUTED}">Name</text>')
    o.append(f'<rect x="700" y="86" width="164" height="26" rx="2" fill="#fff" stroke="{PAPER_LINE}"/>')
    o.append(f'<text class="mono" x="708" y="104" font-size="13" fill="{TITLE}">Erika Mustermann</text>')
    o.append(f'<rect x="700" y="126" width="18" height="18" rx="2" fill="#fff" stroke="{PAPER_LINE}"/>')
    o.append(f'<path d="M704,135 L708,140 L715,130" fill="none" stroke="{RED}" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"/>')
    o.append(f'<text class="sans" x="726" y="140" font-size="12" fill="{BODY}">Subscribe</text>')
    o.append(f'<text class="sans" x="512" y="214" font-size="14" fill="{RED}">See section 2 \u2192</text>')
    o.append(f'<rect x="512" y="218" width="114" height="1.5" fill="{RED}"/>')

    # Detection boxes with labels, appearing one after another.
    boxes = [
        ("text", 88, 58, 276, 62, 0.0),
        ("text", 90, 168, 362, 66, 0.9),
        ("image", 506, 64, 162, 108, 1.8),
        ("form", 692, 68, 180, 84, 2.5),
        ("link", 506, 196, 126, 28, 3.2),
    ]
    for label, x, y, w, h, delay in boxes:
        style = f' style="animation-delay:{delay:.2f}s"'
        o.append(f'<g class="d"{style}>')
        o.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="none" stroke="{RED}" stroke-width="1.5" stroke-dasharray="5 3"/>')
        chip = 8 + len(label) * 7
        o.append(f'<rect x="{x}" y="{y-14}" width="{chip}" height="14" fill="{RED}"/>')
        o.append(f'<text class="mono" x="{x+4}" y="{y-4}" font-size="10" font-weight="600" fill="#fff">{label}</text>')
        o.append("</g>")
    o.append("</svg>")
    return "\n".join(o) + "\n"


ICON_CELLS, ICON_CELL = 16, 8


SMALL = {
    "P": ["111", "101", "111", "100", "100"],
    "D": ["110", "101", "101", "101", "110"],
    "F": ["111", "100", "110", "100", "100"],
}


def icon_pixels():
    """A page with a folded corner, the letters PDF in red and a red reading line, as (x, y, colour) cells of a 16x16 grid."""
    cells = []
    left, right, top, bottom, fold = 2, 13, 1, 14, 3
    for y in range(top, bottom + 1):
        for x in range(left, right + 1):
            corner = y < top + fold and x > right - fold
            if corner and x - (right - fold) > y - top:
                continue
            cells.append((x, y, FOLD if corner else HEAD))
    for i, ch in enumerate("PDF"):
        for r, row in enumerate(SMALL[ch]):
            for c, bit in enumerate(row):
                if bit == "1":
                    cells.append((3 + i * 4 + c, 6 + r, RED_HI if r == 0 else RED))
    for x in range(3, 13):
        cells.append((x, 12, RED_LO if x % 3 == 0 else RED))
    return cells


def icon_svg():
    size = ICON_CELLS * ICON_CELL
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {size} {size}" width="{size}" height="{size}" '
         'role="img" aria-label="Hypapdf" shape-rendering="crispEdges">', f'<rect width="{size}" height="{size}" fill="{BG}"/>']
    for x, y, fill in icon_pixels():
        o.append(f'<rect x="{x*ICON_CELL}" y="{y*ICON_CELL}" width="{ICON_CELL}" height="{ICON_CELL}" fill="{fill}"/>')
    o.append("</svg>")
    return "\n".join(o) + "\n"


def icon_png(path):
    try:
        from PIL import Image, ImageDraw
    except ImportError:
        return False
    scale = 128 // ICON_CELLS
    img = Image.new("RGB", (128, 128), BG)
    draw = ImageDraw.Draw(img)
    for x, y, fill in icon_pixels():
        draw.rectangle([x * scale, y * scale, (x + 1) * scale - 1, (y + 1) * scale - 1], fill=fill)
    img.save(path)
    return True


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(__file__)
    with open(os.path.join(out, "banner.svg"), "w", encoding="utf-8") as f:
        f.write(banner())
    with open(os.path.join(out, "icon.svg"), "w", encoding="utf-8") as f:
        f.write(icon_svg())
    icon_png(os.path.join(out, "icon.png"))
