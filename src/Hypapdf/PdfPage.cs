using System.Buffers;
using Hypapdf.Filters;
using Hypapdf.Text;

namespace Hypapdf;

/// <summary>A page of a <see cref="PdfDocument"/>. Inherited attributes (resources, boxes, rotation) are resolved.</summary>
public sealed class PdfPage
{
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
        using var data = ContentData();
        var sink = new TextSink(data.Memory.Length / 3, options);
        var interpreter = new ContentInterpreter<TextSink>(_document);
        interpreter.Run(data.Memory, Resources, ref sink);
        return sink.Finish();
    }

    /// <summary>Every glyph drawn on the page, in content order, with its position in user space.</summary>
    /// <exception cref="PdfFormatException">A content stream cannot be decoded.</exception>
    public IReadOnlyList<PdfLetter> GetLetters()
    {
        using var data = ContentData();
        var sink = new LetterSink();
        var interpreter = new ContentInterpreter<LetterSink>(_document);
        interpreter.Run(data.Memory, Resources, ref sink);
        return sink.Letters;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Page {Number}";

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
