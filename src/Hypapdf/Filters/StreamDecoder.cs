using Hypapdf.Internal;

namespace Hypapdf.Filters;

/// <summary>Applies decryption and the filter chain of a stream.</summary>
internal static class StreamDecoder
{
    public static byte[] Decode(PdfStream stream, ObjectStore? store)
    {
        var data = DecodeToMemory(stream, store);
        return MemoryOwnsWholeArray(data, out var array) ? array : data.ToArray();
    }

    /// <summary>Decodes without a final copy; the result may be a slice of the file or of a larger buffer.</summary>
    public static ReadOnlyMemory<byte> DecodeToMemory(PdfStream stream, ObjectStore? store)
    {
        var options = store?.Options ?? PdfReadOptions.Default;
        var dict = stream.Dictionary;
        var data = stream.Raw;
        if (store?.Security is { } security && stream.ObjectNumber > 0 && !dict.IsType(PdfName.Type, PdfName.XRef))
        {
            var cryptFilter = CryptFilterName(dict, out var hasCrypt);
            if (!hasCrypt || (cryptFilter is not null && cryptFilter != PdfName.Identity))
            {
                var isMetadata = dict.IsType(PdfName.Type, PdfName.Metadata);
                data = security.DecryptStream(data.Span, stream.ObjectNumber, stream.Generation, cryptFilter, isMetadata);
            }
        }

        var filters = dict.Get(PdfName.Filter);
        var parms = dict.Get(PdfName.DecodeParms);
        switch (filters)
        {
            case PdfName name:
                return IsImageFilter(name) ? data : Apply(name, parms as PdfDictionary ?? (parms as PdfArray)?.Get(0) as PdfDictionary, data, options);
            case PdfArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array.Get(i) is not PdfName filter)
                    {
                        continue;
                    }

                    if (IsImageFilter(filter))
                    {
                        break;
                    }

                    var p = parms is PdfArray pa ? (i < pa.Count ? pa.Get(i) as PdfDictionary : null) : parms as PdfDictionary;
                    data = Apply(filter, p, data, options);
                }

                return data;
            default:
                return data;
        }
    }

    internal static bool IsImageFilter(PdfName filter) =>
        filter.Value is "DCTDecode" or "DCT" or "JPXDecode" or "JBIG2Decode" or "CCITTFaxDecode" or "CCF";

    internal static ReadOnlyMemory<byte> Apply(PdfName filter, PdfDictionary? parms, ReadOnlyMemory<byte> data, PdfReadOptions options)
    {
        var max = options.MaxDecodedStreamBytes;
        ReadOnlyMemory<byte> decoded;
        switch (filter.Value)
        {
            case "FlateDecode":
            case "Fl":
                decoded = Flate.Decode(data, max);
                break;
            case "LZWDecode":
            case "LZW":
                decoded = Lzw.Decode(data.Span, parms?.GetInteger(PdfName.EarlyChange, 1) ?? 1, max);
                break;
            case "ASCIIHexDecode":
            case "AHx":
                return AsciiFilters.DecodeHex(data.Span);
            case "ASCII85Decode":
            case "A85":
                return AsciiFilters.Decode85(data.Span, max);
            case "RunLengthDecode":
            case "RL":
                return RunLength.Decode(data.Span, max);
            default:
                return data;
        }

        return parms is null ? decoded : Predictor.Apply(decoded, parms, max);
    }

    private static bool MemoryOwnsWholeArray(ReadOnlyMemory<byte> memory, out byte[] array)
    {
        if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(memory, out var segment) &&
            segment.Offset == 0 && segment.Array is not null && segment.Count == segment.Array.Length)
        {
            array = segment.Array;
            return true;
        }

        array = [];
        return false;
    }

    private static PdfName? CryptFilterName(PdfDictionary dict, out bool hasCrypt)
    {
        hasCrypt = false;
        var filter = dict.Get(PdfName.Filter);
        if (filter is PdfName f && f == PdfName.Crypt)
        {
            hasCrypt = true;
            return dict.GetDictionary(PdfName.DecodeParms)?.GetName(PdfName.Name);
        }

        if (filter is PdfArray { Count: > 0 } a && a.Get(0) is PdfName f0 && f0 == PdfName.Crypt)
        {
            hasCrypt = true;
            return ((dict.Get(PdfName.DecodeParms) as PdfArray)?.Get(0) as PdfDictionary)?.GetName(PdfName.Name);
        }

        return null;
    }
}
