namespace Hypapdf;

/// <summary>How <see cref="PdfPage.ExtractText(PdfTextOptions?)"/> orders the text of a page.</summary>
public enum PdfTextLayout
{
    /// <summary>
    /// The order in which the page draws its text, with spaces and line feeds inferred from glyph positions. The
    /// fastest mode; good for single-column pages and for search indexes.
    /// </summary>
    ContentOrder,

    /// <summary>
    /// Words are grouped into lines and blocks (paragraphs, columns, cells) by position, and the blocks are put in
    /// reading order: columns left to right, top to bottom. Blocks are separated by an empty line.
    /// </summary>
    ReadingOrder,

    /// <summary>
    /// Like <see cref="ReadingOrder"/>, but the pages of a tagged PDF follow its structure tree: one or more blocks per
    /// paragraph, heading, list item or table cell, in the author's order, so tables are read row by row. Pages of
    /// untagged documents, documents whose tags are marked as suspect, and pages whose text is mostly not tagged are
    /// laid out as in <see cref="ReadingOrder"/>.
    /// </summary>
    StructureOrder,
}

/// <summary>A word: glyphs on one baseline with no gap between them.</summary>
public sealed class PdfWord
{
    internal PdfWord(string text, PdfRectangle bounds, double fontSize, string fontName, double rotation, double baselineX, double baselineY, double endX, double endY, Text.MarkedContent marked)
    {
        Marked = marked;
        Text = text;
        Bounds = bounds;
        FontSize = fontSize;
        FontName = fontName;
        Rotation = rotation;
        BaselineX = baselineX;
        BaselineY = baselineY;
        EndX = endX;
        EndY = endY;
    }

    /// <summary>The text of the word.</summary>
    public string Text { get; }

    /// <summary>The box around the word's glyphs (from the font's ascent to its descent) in user space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The largest font size of the word's glyphs, in user space.</summary>
    public double FontSize { get; }

    /// <summary>The font of the word's first glyph, without a subset prefix; empty if unknown.</summary>
    public string FontName { get; }

    /// <summary>The direction of the baseline in degrees counterclockwise from the x axis (0 for normal text).</summary>
    public double Rotation { get; }

    internal double BaselineX { get; }

    internal double BaselineY { get; }

    internal double EndX { get; }

    internal double EndY { get; }

    /// <summary>The marked-content sequence of the word's first glyph.</summary>
    internal Text.MarkedContent Marked { get; }

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>A line: words on one baseline, without a column gap between them.</summary>
public sealed class PdfTextLine
{
    internal PdfTextLine(IReadOnlyList<PdfWord> words)
    {
        Words = words;
        Bounds = Union(words.Select(w => w.Bounds));
        Text = string.Join(' ', words.Select(w => w.Text));
    }

    /// <summary>The words from left to right (along the baseline).</summary>
    public IReadOnlyList<PdfWord> Words { get; }

    /// <summary>The box around the line's words in user space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The words separated by single spaces.</summary>
    public string Text { get; }

    /// <inheritdoc/>
    public override string ToString() => Text;

    internal static PdfRectangle Union(IEnumerable<PdfRectangle> boxes)
    {
        double left = double.MaxValue, bottom = double.MaxValue, right = double.MinValue, top = double.MinValue;
        foreach (var b in boxes)
        {
            left = Math.Min(left, b.Left);
            bottom = Math.Min(bottom, b.Bottom);
            right = Math.Max(right, b.Right);
            top = Math.Max(top, b.Top);
        }

        return left <= right ? new PdfRectangle(left, bottom, right, top) : default;
    }
}

/// <summary>A block of consecutive lines: a paragraph, a column fragment, a table cell or a heading.</summary>
public sealed class PdfTextBlock
{
    internal PdfTextBlock(IReadOnlyList<PdfTextLine> lines)
    {
        Lines = lines;
        Bounds = PdfTextLine.Union(lines.Select(l => l.Bounds));
        Text = string.Join('\n', lines.Select(l => l.Text));
    }

    /// <summary>The lines from top to bottom.</summary>
    public IReadOnlyList<PdfTextLine> Lines { get; }

    /// <summary>The box around the block's lines in user space.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The lines separated by line feeds.</summary>
    public string Text { get; }

    /// <inheritdoc/>
    public override string ToString() => Text;
}
