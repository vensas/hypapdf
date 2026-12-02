using System.Buffers;
using Hypapdf.Filters;
using Hypapdf.Text;

namespace Hypapdf;

/// <summary>A page of a <see cref="PdfDocument"/>. Inherited attributes (resources, boxes, rotation) are resolved.</summary>
public sealed class PdfPage
{
    private const int HiddenFlag = 2;
    private const int NoViewFlag = 32;

    private readonly PdfDocument _document;
    private readonly PdfArray? _mediaBox;
    private readonly PdfArray? _cropBox;
    private readonly PdfObject? _rotate;

    internal PdfPage(PdfDocument document, PdfDictionary dictionary, int number, PdfDictionary? resources, PdfArray? mediaBox, PdfArray? cropBox, PdfObject? rotate)
    {
        _document = document;
        Dictionary = dictionary;
        Number = number;
        Resources = resources ?? PdfDictionary.Empty;
        _mediaBox = mediaBox;
        _cropBox = cropBox;
        _rotate = rotate;
    }

    /// <summary>The 1-based page number.</summary>
    public int Number { get; }

    /// <summary>The page dictionary.</summary>
    public PdfDictionary Dictionary { get; }

    /// <summary>The resource dictionary, inherited from the page tree if the page has none; empty if there is none.</summary>
    public PdfDictionary Resources { get; }

    /// <summary>The media box; US Letter if the page declares no valid one.</summary>
    public PdfRectangle MediaBox => PdfRectangle.FromArray(_mediaBox) ?? PdfRectangle.Letter;

    /// <summary>The crop box (the visible region), clipped to the media box; the media box if the page declares none.</summary>
    public PdfRectangle CropBox => PdfRectangle.FromArray(_cropBox) is { } crop ? crop.Intersect(MediaBox) : MediaBox;

    /// <summary>The clockwise rotation in degrees when displayed: 0, 90, 180 or 270.</summary>
    public int Rotation
    {
        get
        {
            var degrees = _rotate is { IsNumber: true } n ? (int)n.NumberValue : 0;
            degrees %= 360;
            if (degrees < 0)
            {
                degrees += 360;
            }

            return degrees / 90 * 90;
        }
    }

    /// <summary>The displayed width in points (the crop box, rotated).</summary>
    public double Width => Rotation is 90 or 270 ? CropBox.Height : CropBox.Width;

    /// <summary>The displayed height in points (the crop box, rotated).</summary>
    public double Height => Rotation is 90 or 270 ? CropBox.Width : CropBox.Height;

    internal PdfDocument Document => _document;

    /// <summary>The decoded content stream bytes; several content streams are joined with a line feed.</summary>
    public byte[] GetContentData()
    {
        using var data = ContentData();
        return data.Memory.ToArray();
    }

    /// <summary>
    /// The text of the page in content order: words are separated by spaces and lines by line feeds where the glyph
    /// positions show a gap or a new line. Text in Form XObjects is included; text drawn as images is not.
    /// </summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public string ExtractText(PdfTextOptions? options = null)
    {
        options ??= PdfTextOptions.Default;
        if (options.Layout != PdfTextLayout.ContentOrder)
        {
            return string.Join("\n\n", GetTextBlocks(options).Select(b => b.Text));
        }

        using var data = ContentData();
        var sink = new TextSink(data.Memory.Length / 3, options);
        var interpreter = ContentInterpreter<TextSink>.Rent(_document);
        try
        {
            interpreter.Run(data.Memory, Resources, ref sink);
            if (options.IncludeAnnotations)
            {
                RunAnnotations(interpreter, ref sink);
            }
        }
        finally
        {
            interpreter.Return();
        }

        return sink.Finish();
    }

    /// <summary>
    /// The words of the page in content order, with their bounding boxes. A word ends at whitespace, at a gap of more
    /// than <see cref="PdfTextOptions.WordGapRatio"/> of the font size, or where the text moves to another line.
    /// </summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public IReadOnlyList<PdfWord> GetWords(PdfTextOptions? options = null)
    {
        options ??= PdfTextOptions.Default;
        using var data = ContentData();
        var sink = new WordSink(options, options.Layout == PdfTextLayout.StructureOrder && _document.IsTagged);
        var interpreter = ContentInterpreter<WordSink>.Rent(_document);
        try
        {
            interpreter.Run(data.Memory, Resources, ref sink);
            if (options.IncludeAnnotations)
            {
                RunAnnotations(interpreter, ref sink);
            }
        }
        finally
        {
            interpreter.Return();
        }

        return sink.Finish();
    }

    /// <summary>
    /// The text of the page as blocks of lines in reading order: words are grouped into lines by baseline, lines are
    /// split at column gaps and grouped into blocks, and the blocks are ordered column by column, top to bottom. With
    /// <see cref="PdfTextLayout.StructureOrder"/>, the blocks of a page of a tagged PDF follow the structure tree
    /// instead: the text of each block-level structure element (paragraph, heading, list item, table cell) in tree
    /// order. Text the tree does not refer to joins a tagged line it sits on, or is placed before the first tagged block
    /// that starts lower on the page.
    /// </summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public IReadOnlyList<PdfTextBlock> GetTextBlocks(PdfTextOptions? options = null)
    {
        options ??= PdfTextOptions.Default;
        var words = GetWords(options);
        if (options.Layout == PdfTextLayout.StructureOrder
            && _document.Structure?.ForPage(Dictionary) is { } items
            && StructureLayout.Build(words, items) is { } blocks)
        {
            return blocks;
        }

        return LayoutEngine.Build([.. words]);
    }

    /// <summary>
    /// The images the page draws, in content order: image XObjects (also inside Form XObjects) and inline images,
    /// each with the rectangle it covers, followed by the images in visible annotation appearances (stamps, signatures)
    /// unless <paramref name="includeAnnotations"/> is false. An image drawn twice is listed twice; images that only serve
    /// as soft masks are not listed.
    /// </summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public IReadOnlyList<PdfImage> GetImages(bool includeAnnotations = true)
    {
        using var data = ContentData();
        var sink = new ImageSink();
        var interpreter = ContentInterpreter<ImageSink>.Rent(_document);
        try
        {
            interpreter.Run(data.Memory, Resources, ref sink);
            if (includeAnnotations)
            {
                RunAnnotations(interpreter, ref sink);
            }
        }
        finally
        {
            interpreter.Return();
        }

        return sink.Images;
    }

    /// <summary>
    /// The link annotations of the page with their rectangles and targets: a page of this document (explicit or named
    /// destinations, GoTo actions), a URL (URI actions) or another file (GoToR and Launch actions).
    /// </summary>
    public IReadOnlyList<PdfLink> GetLinks() => _document.Navigation.ReadLinks(this);

    /// <summary>
    /// The files attached to the page through file attachment annotations, in annotation order, with their rectangles.
    /// Annotations that only refer to an external file (no embedded file stream) are skipped.
    /// <see cref="PdfDocument.EmbeddedFiles"/> does not include these files.
    /// </summary>
    public IReadOnlyList<PdfFileAttachment> GetFileAttachments() => Attachments.EmbeddedFileReader.ReadPage(this);

    /// <summary>Every glyph drawn on the page, in content order, with its position in user space.</summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public IReadOnlyList<PdfLetter> GetLetters()
    {
        using var data = ContentData();
        var sink = new LetterSink();
        var interpreter = ContentInterpreter<LetterSink>.Rent(_document);
        try
        {
            interpreter.Run(data.Memory, Resources, ref sink);
            RunAnnotations(interpreter, ref sink);
        }
        finally
        {
            interpreter.Return();
        }

        return sink.Letters;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Page {Number}";

    /// <summary>
    /// Runs the normal appearance of each visible annotation (form fields, free text, stamps), mapping its bounding box
    /// onto the annotation rectangle as the PDF specification describes (12.5.5).
    /// </summary>
    private void RunAnnotations<TSink>(ContentInterpreter<TSink> interpreter, ref TSink sink)
        where TSink : struct, IGlyphSink
    {
        if (Dictionary.GetArray("Annots") is not { } annots)
        {
            return;
        }

        var store = _document.Store;
        for (var i = 0; i < annots.Count; i++)
        {
            if (store.ResolveTransient(annots[i]) is not PdfDictionary annot || (annot.GetInteger("F", 0) & (HiddenFlag | NoViewFlag)) != 0 || annot.GetName("Subtype") == "Popup")
            {
                continue;
            }

            var normal = annot.GetDictionary("AP")?.Get("N");
            if (normal is PdfDictionary states && normal is not PdfStream)
            {
                normal = annot.GetName("AS") is { } state ? states.Get(state) : null;
            }

            if (normal is not PdfStream form || PdfRectangle.FromArray(annot.GetArray("Rect")) is not { } rect)
            {
                continue;
            }

            var matrix = Matrix.FromArray(form.Dictionary.GetArray(PdfName.Matrix));
            var box = PdfRectangle.FromArray(form.Dictionary.GetArray(PdfName.BBox)) ?? rect;
            var (x1, y1) = matrix.Transform(box.Left, box.Bottom);
            var (x2, y2) = matrix.Transform(box.Right, box.Top);
            var (x3, y3) = matrix.Transform(box.Left, box.Top);
            var (x4, y4) = matrix.Transform(box.Right, box.Bottom);
            var left = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4));
            var right = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4));
            var bottom = Math.Min(Math.Min(y1, y2), Math.Min(y3, y4));
            var top = Math.Max(Math.Max(y1, y2), Math.Max(y3, y4));
            if (right - left <= 0 || top - bottom <= 0)
            {
                continue;
            }

            var sx = rect.Width / (right - left);
            var sy = rect.Height / (top - bottom);
            var fit = new Matrix(sx, 0, 0, sy, rect.Left - (left * sx), rect.Bottom - (bottom * sy));
            interpreter.RunAppearance(form, matrix.Multiply(fit), ref sink);
        }
    }

    internal PooledData ContentData()
    {
        var store = _document.Store;
        switch (Dictionary.Get(PdfName.Contents))
        {
            case PdfStream stream:
                return StreamDecoder.DecodePooled(stream, store);
            case PdfArray array:
            {
                var parts = new List<PooledData>(array.Count);
                try
                {
                    var total = 0L;
                    for (var i = 0; i < array.Count; i++)
                    {
                        if (array.Get(i) is PdfStream part)
                        {
                            var decoded = StreamDecoder.DecodePooled(part, store);
                            parts.Add(decoded);
                            total += decoded.Memory.Length + 1;
                        }
                    }

                    if (total > store.Options.MaxDecodedStreamBytes)
                    {
                        throw new PdfFormatException($"The page content decodes to more than {store.Options.MaxDecodedStreamBytes} bytes (PdfReadOptions.MaxDecodedStreamBytes).");
                    }

                    var joined = ArrayPool<byte>.Shared.Rent((int)Math.Max(1, total));
                    var pos = 0;
                    foreach (var part in parts)
                    {
                        part.Memory.Span.CopyTo(joined.AsSpan(pos));
                        pos += part.Memory.Length;
                        joined[pos++] = (byte)'\n';
                    }

                    return new PooledData(joined.AsMemory(0, pos), rented: true);
                }
                finally
                {
                    foreach (var part in parts)
                    {
                        part.Dispose();
                    }
                }
            }

            default:
                return default;
        }
    }
}
