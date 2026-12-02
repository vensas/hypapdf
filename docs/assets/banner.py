"""Generates the README banner (banner.svg) and the package icon (icon.svg, and icon.png if Pillow is installed).

    python3 docs/assets/banner.py docs/assets

The style follows Hypaxel's banner (pixel blocks, the name in block letters, a little animation), but the picture is a
PDF page whose lines of text are selected one after another, and the accent is red.
"""

import os
import sys

C, COLS, ROWS = 20, 48, 14
W, H = C * COLS, C * ROWS
LOWER = {
    "h": ["10000", "10000", "10110", "11001", "10001", "10001", "10001", "00000", "00000"],
    "y": ["00000", "00000", "10001", "10001", "10001", "10011", "01101", "00001", "01110"],
    "p": ["00000", "00000", "11110", "10001", "10001", "10001", "11110", "10000", "10000"],
    "a": ["00000", "00000", "01110", "00001", "01111", "10001", "01111", "00000", "00000"],
    "d": ["00001", "00001", "01101", "10011", "10001", "10001", "01111", "00000", "00000"],
    "f": ["00110", "01001", "01000", "11110", "01000", "01000", "01000", "00000", "00000"],
}
BG, HEAD, LINE, LABEL = "#140b0c", "#21110f", "#3a1d1c", "#8a5a57"
WHITE, WHITE_HI = "#f3e9e7", "#ffffff"
RED, RED_HI, RED_LO = "#ef4444", "#fca5a5", "#b91c1c"
FOLD = "#6b3330"


PAPER, PAPER_FOLD, PAPER_EDGE, INK, BACK_PAGE = "#f3e9e7", "#d6bdb9", "#b89c98", "#a88c88", "#3a2422"
TAGLINE = "%PDF-1.7  text \u00b7 layout \u00b7 forms \u00b7 images \u00b7 links"


def banner():
    """A pixel-art PDF page whose text lines are selected one after another, next to the hypapdf wordmark."""
    p = 10
    o = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" width="{W}" height="{H}" role="img" '
         'aria-label="hypapdf: fast, dependency-free PDF reading" shape-rendering="crispEdges">']
    o.append("""<style>
.t{font-family:ui-monospace,SFMono-Regular,Menlo,Consolas,monospace;font-size:17px;font-weight:600;fill:#e7b8b4}
.h{animation:h 6s steps(1,end) infinite;opacity:0}
.c{animation:c 1.2s steps(1,end) infinite}
@keyframes h{0%{opacity:0}3%{opacity:.85}75%{opacity:.85}100%{opacity:0}}
@keyframes c{50%{opacity:0}}
@media (prefers-reduced-motion:reduce){.h{animation:none;opacity:.85}.c{animation:none}}
</style>""")
    o.append(f'<rect width="{W}" height="{H}" fill="{BG}"/>')

    def block(x, y, w, h, fill, extra=""):
        o.append(f'<rect x="{x*p}" y="{y*p}" width="{w*p}" height="{h*p}" fill="{fill}"{extra}/>')

    # A page behind, then the front page with a folded top-right corner: the corner triangle is cut away and the
    # flap below the diagonal is drawn darker.
    left, top, width, height, fold = 6, 3, 21, 22, 4
    block(left + 2, top + 2, width, height, BACK_PAGE)
    for y in range(height):
        block(left, top + y, width - fold if y < fold else width, 1, PAPER)
    for dy in range(fold):
        for dx in range(fold):
            if dx < dy:
                block(left + width - fold + dx, top + dy, 1, 1, PAPER_FOLD)
            elif dx == dy:
                block(left + width - fold + dx, top + dy, 1, 1, PAPER_EDGE)

    # The PDF badge in the page's top-left corner.
    for i, ch in enumerate("PDF"):
        for r, row in enumerate(SMALL[ch]):
            for c, bit in enumerate(row):
                if bit == "1":
                    block(left + 2 + i * 4 + c, top + 2 + r, 1, 1, RED_HI if r == 0 else RED)

    # Lines of text; a red selection runs over them one after another.
    lines = [15, 13, 16, 9, 15, 11]
    y = top + 9
    delay = 0.0
    for length in lines:
        if length:
            block(left + 2, y, length, 1, INK)
            o.append(f'<rect class="h" x="{(left+2)*p-2}" y="{y*p-2}" width="{length*p+4}" height="{p+4}" fill="{RED}" style="animation-delay:{delay:.2f}s"/>')
            delay += 0.35
        y += 2
    o.append(f'<rect x="{left*p}" y="{top*p}" width="1" height="{height*p}" fill="{PAPER_EDGE}" opacity=".4"/>')

    # The wordmark in 14-pixel blocks, lowercase with ascenders and descenders: hypa in white, pdf in red. The top
    # pixel of each column is drawn lighter, as in Hypaxel's banner.
    s, x0, y0 = 14, 340, 30
    for i, ch in enumerate("hypapdf"):
        red = i >= 4
        glyph = LOWER[ch]
        for r, row in enumerate(glyph):
            for c, bit in enumerate(row):
                if bit == "1":
                    top_of_column = all(glyph[k][c] == "0" for k in range(r))
                    fill = (RED_HI if top_of_column else RED) if red else (WHITE_HI if top_of_column else WHITE)
                    o.append(f'<rect x="{x0 + (i*6 + c)*s}" y="{y0 + r*s}" width="{s-1}" height="{s-1}" fill="{fill}"/>')

    ty = y0 + 9 * s + 44
    o.append(f'<text class="t" x="{x0}" y="{ty}">{TAGLINE}</text>')
    o.append(f'<rect class="c" x="{x0 + len(TAGLINE) * 10.25 + 6:.0f}" y="{ty - 15}" width="10" height="19" fill="{RED_HI}"/>')
    o.append("</svg>")
    return "\n".join(o) + "\n"


ICON_CELLS, ICON_CELL = 16, 8


SMALL = {
    "P": ["111", "101", "111", "100", "100"],
    "D": ["110", "101", "101", "101", "110"],
    "F": ["111", "100", "110", "100", "100"],
}


def icon_pixels():
    """The banner's page in miniature on a 16x16 grid: paper with a folded corner, the PDF badge and two lines of
    text, the second one selected in red. Returns (x, y, colour) cells."""
    cells = []
    left, top, right, bottom, fold = 2, 1, 13, 14, 3
    for y in range(top, bottom + 1):
        for x in range(left, right + 1):
            dx, dy = x - (right - fold + 1), y - top
            if y < top + fold and dx >= 0:
                if dx < dy:
                    cells.append((x, y, PAPER_FOLD))
                elif dx == dy:
                    cells.append((x, y, PAPER_EDGE))
                continue
            cells.append((x, y, PAPER))
    for i, ch in enumerate("PDF"):
        for r, row in enumerate(SMALL[ch]):
            for c, bit in enumerate(row):
                if bit == "1":
                    cells.append((3 + i * 4 + c, 4 + r, RED_HI if r == 0 else RED))
    for x in range(3, 12):
        cells.append((x, 10, INK))
    for x in range(3, 13):
        cells.append((x, 12, RED))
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
