using System.Buffers;
using System.Runtime.InteropServices;
using Hypapdf.Internal;

namespace Hypapdf.Filters;

/// <summary>Applies decryption and the filter chain of a stream.</summary>
internal static class StreamDecoder
{
    /// <summary>
    /// Decodes a stream into an array of its own. A positive <paramref name="sizeHint"/> is the expected decoded size
    /// (known for raw images); the last filter then decodes into one array of that size when the data matches it.
    /// </summary>
    public static byte[] Decode(PdfStream stream, ObjectStore? store, int sizeHint = 0)
    {
        if (store is not null && sizeHint <= 0)
        {
            using var pooled = DecodePooled(stream, store);
            if (pooled.IsRented)
            {
                return pooled.Memory.ToArray();
            }
        }

        var data = DecodeToMemory(stream, store, sizeHint: sizeHint);
        return MemoryOwnsWholeArray(data, out var array) ? array : data.ToArray();
    }

    /// <summary>Decodes an embedded file stream, which the /EFF crypt filter may encrypt differently from other streams.</summary>
    public static byte[] DecodeEmbeddedFile(PdfStream stream, ObjectStore? store)
    {
        var data = DecodeToMemory(stream, store, isEmbeddedFile: true);
        return MemoryOwnsWholeArray(data, out var array) ? array : data.ToArray();
    }

    /// <summary>Decodes without a final copy; the result may be a slice of the file or of a larger buffer.</summary>
    public static ReadOnlyMemory<byte> DecodeToMemory(PdfStream stream, ObjectStore? store, bool isEmbeddedFile = false, int sizeHint = 0)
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
                isEmbeddedFile |= dict.IsType(PdfName.Type, PdfName.EmbeddedFile);
                data = security.DecryptStream(data.Span, stream.ObjectNumber, stream.Generation, cryptFilter, isMetadata, isEmbeddedFile);
            }
        }

        var filters = dict.Get(PdfName.Filter);
        var parms = dict.Get(PdfName.DecodeParms);
        switch (filters)
        {
            case PdfName name:
                return IsImageFilter(name) ? data : Apply(name, parms as PdfDictionary ?? (parms as PdfArray)?.Get(0) as PdfDictionary, data, options, sizeHint);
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
                    data = Apply(filter, p, data, options, i == array.Count - 1 ? sizeHint : 0);
                }

                return data;
            default:
                return data;
        }
    }

    /// <summary>
    /// Decodes a stream whose bytes are only needed for a while (page content). For the common case of one FlateDecode
    /// filter the buffer is rented; dispose the result to return it.
    /// </summary>
    public static PooledData DecodePooled(PdfStream stream, ObjectStore store)
    {
        var dict = stream.Dictionary;
        if (dict.Get(PdfName.Filter) is PdfName filter && (ReferenceEquals(filter, PdfName.FlateDecode) || filter.Value == "Fl") &&
            dict.Get(PdfName.DecodeParms) is null)
        {
            var input = stream.Raw;
            byte[]? decrypted = null;
            if (store.Security is { } security && stream.ObjectNumber > 0)
            {
                if (dict.IsType(PdfName.Type, PdfName.EmbeddedFile))
                {
                    return new PooledData(DecodeToMemory(stream, store), rented: false);
                }

                if (!security.TryDecryptStreamPooled(input.Span, stream.ObjectNumber, stream.Generation, out decrypted, out var length))
                {
                    return new PooledData(DecodeToMemory(stream, store), rented: false);
                }

                input = decrypted.AsMemory(0, length);
            }

            try
            {
                return new PooledData(Flate.Decode(input, store.Options.MaxDecodedStreamBytes, ArrayPool<byte>.Shared), rented: true);
            }
            finally
            {
                if (decrypted is not null)
                {
                    ArrayPool<byte>.Shared.Return(decrypted);
                }
            }
        }

        return new PooledData(DecodeToMemory(stream, store), rented: false);
    }

    internal static bool IsImageFilter(PdfName filter) =>
        filter.Value is "DCTDecode" or "DCT" or "JPXDecode" or "JBIG2Decode" or "CCITTFaxDecode" or "CCF";

    internal static ReadOnlyMemory<byte> Apply(PdfName filter, PdfDictionary? parms, ReadOnlyMemory<byte> data, PdfReadOptions options, int sizeHint = 0)
    {
        var max = options.MaxDecodedStreamBytes;
        ReadOnlyMemory<byte> decoded;
        switch (filter.Value)
        {
            case "FlateDecode":
            case "Fl":
                if (parms is not null && Predictor.IsActive(parms) && sizeHint > 0)
                {
                    return Predictor.ApplyInPlace(Flate.Decode(data, max, pool: null, Predictor.PredictedSize(parms, sizeHint)), parms, max);
                }

                if (parms is not null && Predictor.IsActive(parms))
                {
                    var inflated = Flate.Decode(data, max, ArrayPool<byte>.Shared);
                    try
                    {
                        return Predictor.Apply(inflated, parms, max);
                    }
                    finally
                    {
                        if (MemoryMarshal.TryGetArray(inflated, out var segment) && segment.Array is { Length: > 0 } rented)
                        {
                            ArrayPool<byte>.Shared.Return(rented);
                        }
                    }
                }

                decoded = Flate.Decode(data, max, pool: null, parms is null ? sizeHint : 0);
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
        if (MemoryMarshal.TryGetArray(memory, out var segment) &&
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

/// <summary>Decoded bytes that may live in a rented array.</summary>
internal readonly struct PooledData(ReadOnlyMemory<byte> memory, bool rented) : IDisposable
{
    public ReadOnlyMemory<byte> Memory { get; } = memory;

    public bool IsRented => rented;

    public void Dispose()
    {
        if (rented && MemoryMarshal.TryGetArray(Memory, out var segment) && segment.Array is { Length: > 0 } array)
        {
            ArrayPool<byte>.Shared.Return(array);
        }
    }
}
