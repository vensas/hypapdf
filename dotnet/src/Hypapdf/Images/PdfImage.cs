namespace Hypapdf;

/// <summary>How the samples of an image are stored in the file.</summary>
public enum PdfImageFormat
{
    /// <summary>Uncompressed samples, or samples under general-purpose filters (Flate, LZW, ...); see <see cref="PdfImage.ToPng"/>.</summary>
    Raw,

    /// <summary>A JPEG file (DCTDecode): <see cref="PdfImage.GetEncodedData"/> returns bytes that can be saved as .jpg.</summary>
    Jpeg,

    /// <summary>A JPEG 2000 codestream (JPXDecode), which can be saved as .jp2.</summary>
    Jpeg2000,

    /// <summary>JBIG2 bi-level data (JBIG2Decode); the global segments are in /JBIG2Globals.</summary>
    Jbig2,

    /// <summary>CCITT Group 3 or 4 fax data (CCITTFaxDecode).</summary>
    CcittFax,
}

/// <summary>An image drawn on a page: an image XObject or an inline image.</summary>
public sealed class PdfImage
{
    private readonly PdfObject? _colorSpace;
    private readonly PdfDictionary _resources;

    internal PdfImage(PdfStream stream, string? name, PdfRectangle bounds, bool isInline, PdfDictionary resources)
    {
        Stream = stream;
        Name = name;
        Bounds = bounds;
        IsInline = isInline;
        _resources = resources;
        var dict = stream.Dictionary;
        Width = (int)Math.Max(0, dict.GetInteger(PdfName.Width, 0));
        Height = (int)Math.Max(0, dict.GetInteger(PdfName.Height, 0));
        IsMask = dict.GetBoolean("ImageMask");
        BitsPerComponent = IsMask ? 1 : (int)dict.GetInteger(PdfName.BitsPerComponent, 8);
        _colorSpace = dict.Get("ColorSpace");
        ColorSpace = IsMask ? "ImageMask" : ColorSpaces.Describe(_colorSpace, resources);
        Components = IsMask ? 1 : ColorSpaces.Components(_colorSpace, resources);
        Format = DetectFormat(dict);
    }

    /// <summary>The image width in samples.</summary>
    public int Width { get; }

    /// <summary>The image height in samples.</summary>
    public int Height { get; }

    /// <summary>Bits per colour component (1, 2, 4, 8 or 16); 1 for image masks.</summary>
    public int BitsPerComponent { get; }

    /// <summary>The colour space, such as "DeviceRGB", "ICCBased", "Indexed DeviceRGB" or "ImageMask".</summary>
    public string ColorSpace { get; }

    /// <summary>Colour components per sample (1 for gray, indexed and masks, 3 for RGB, 4 for CMYK).</summary>
    public int Components { get; }

    /// <summary>True for a stencil mask (/ImageMask): 1-bit samples that mark where the fill colour is painted.</summary>
    public bool IsMask { get; }

    /// <summary>True if the image has a soft mask (/SMask) with transparency.</summary>
    public bool HasSoftMask => Stream.Dictionary.ContainsKey("SMask");

    /// <summary>How the samples are stored.</summary>
    public PdfImageFormat Format { get; }

    /// <summary>The usual file extension for <see cref="GetEncodedData"/> (or for <see cref="ToPng"/> when the format is raw).</summary>
    public string FileExtension => Format switch
    {
        PdfImageFormat.Jpeg => ".jpg",
        PdfImageFormat.Jpeg2000 => ".jp2",
        PdfImageFormat.Jbig2 => ".jbig2",
        PdfImageFormat.CcittFax => ".ccitt",
        _ => ".png",
    };

    /// <summary>The rectangle the image covers on the page, in user space (the image's unit square mapped by the current transformation).</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The resource name the content stream used (without the slash); null for inline images.</summary>
    public string? Name { get; }

    /// <summary>True for an inline image (BI ... ID ... EI in the content stream).</summary>
    public bool IsInline { get; }

    /// <summary>The image stream (for inline images, a stream built from the inline dictionary with full key names).</summary>
    public PdfStream Stream { get; }

    /// <summary>
    /// The image data decrypted and decoded up to its image filter: a complete JPEG or JPEG 2000 file for those formats,
    /// the decoded samples for raw images.
    /// </summary>
    /// <exception cref="PdfFormatException">The data cannot be decoded.</exception>
    public byte[] GetEncodedData() => Stream.GetData();

    /// <summary>
    /// The image as a PNG file, for raw images in gray, RGB, CMYK (converted to RGB), indexed and ICC-based colour
    /// spaces with 1 to 16 bits per component, and for image masks; null for other formats and colour spaces.
    /// </summary>
    /// <exception cref="PdfFormatException">The data cannot be decoded or is too large.</exception>
    public byte[]? ToPng()
    {
        if (Format != PdfImageFormat.Raw || !PngWriter.CanEncode(this, _colorSpace, _resources))
        {
            return null;
        }

        var samples = Filters.StreamDecoder.DecodeToMemory(Stream, Stream.Store, sizeHint: PngWriter.SampleBytes(this));
        return PngWriter.Encode(this, samples, _colorSpace, _resources);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{(IsInline ? "inline image" : Name)} {Width}x{Height} {ColorSpace} {BitsPerComponent} bpc {Format}";

    private static PdfImageFormat DetectFormat(PdfDictionary dict)
    {
        var filter = dict.Get(PdfName.Filter);
        PdfName? last = filter switch
        {
            PdfName n => n,
            PdfArray { Count: > 0 } a => a.Get(a.Count - 1) as PdfName,
            _ => null,
        };

        return last?.Value switch
        {
            "DCTDecode" or "DCT" => PdfImageFormat.Jpeg,
            "JPXDecode" => PdfImageFormat.Jpeg2000,
            "JBIG2Decode" => PdfImageFormat.Jbig2,
            "CCITTFaxDecode" or "CCF" => PdfImageFormat.CcittFax,
            _ => PdfImageFormat.Raw,
        };
    }
}
