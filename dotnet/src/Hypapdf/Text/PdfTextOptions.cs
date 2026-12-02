namespace Hypapdf;

/// <summary>Options for text extraction.</summary>
public sealed class PdfTextOptions
{
    /// <summary>
    /// Pages extracted at the same time by <see cref="PdfDocument.ExtractText(PdfTextOptions?)"/>: 1 (the default) reads
    /// them one after another, 0 or less uses every processor.
    /// </summary>
    public int MaxDegreeOfParallelism { get; init; } = 1;

    /// <summary>
    /// The gap between two glyphs, as a fraction of the font size, above which a space is inserted (default 0.15).
    /// </summary>
    public double WordGapRatio { get; init; } = 0.15;

    /// <summary>
    /// The offset across the line direction, as a fraction of the font size, above which a new line starts (default 0.5).
    /// </summary>
    public double LineGapRatio { get; init; } = 0.5;

    /// <summary>Skip glyphs drawn again at (almost) the position of a recent identical glyph, as done to fake bold text (default true).</summary>
    public bool RemoveDuplicateGlyphs { get; init; } = true;

    /// <summary>
    /// Include the text of visible annotations, such as filled-in form fields and free-text notes, after the page text
    /// (default true).
    /// </summary>
    public bool IncludeAnnotations { get; init; } = true;

    /// <summary>The order of the text: <see cref="PdfTextLayout.ContentOrder"/> (the default) or <see cref="PdfTextLayout.ReadingOrder"/>.</summary>
    public PdfTextLayout Layout { get; init; } = PdfTextLayout.ContentOrder;

    /// <summary>
    /// Follow the structure tree of a tagged PDF in <see cref="PdfTextLayout.ReadingOrder"/> and
    /// <see cref="PdfPage.GetTextBlocks(PdfTextOptions?)"/> (default true). Pages of untagged documents, documents whose
    /// tags are marked as suspect, and pages whose text is mostly not tagged are always laid out by position. Set it to
    /// false to lay out tagged pages by position too.
    /// </summary>
    public bool UseStructureTree { get; init; } = true;

    /// <summary>
    /// Include text marked as an artifact (running headers and footers, page numbers, watermarks) in tagged documents
    /// (default true). When false, it is left out of the text, the words and the blocks.
    /// </summary>
    public bool IncludeArtifacts { get; init; } = true;

    internal static PdfTextOptions Default { get; } = new();
}

/// <summary>A glyph drawn on a page.</summary>
/// <param name="Value">The Unicode text of the glyph (one or more characters; empty if the font maps it to nothing).</param>
/// <param name="X">The x coordinate of the glyph origin in user space.</param>
/// <param name="Y">The y coordinate of the glyph origin (on the baseline) in user space.</param>
/// <param name="EndX">The x coordinate of the origin after the glyph's advance.</param>
/// <param name="EndY">The y coordinate of the origin after the glyph's advance.</param>
/// <param name="FontSize">The font size in user space (the height of the em square after all transformations).</param>
/// <param name="FontName">The base font name, without a subset prefix; empty if unknown.</param>
public sealed record PdfLetter(string Value, double X, double Y, double EndX, double EndY, double FontSize, string FontName)
{
    /// <summary>The advance width in user space.</summary>
    public double Width => Math.Sqrt(((EndX - X) * (EndX - X)) + ((EndY - Y) * (EndY - Y)));
}
