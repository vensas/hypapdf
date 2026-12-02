using Hypapdf.Internal;

namespace Hypapdf;

/// <summary>A PDF stream: a dictionary and the bytes that follow it in the file.</summary>
public sealed class PdfStream : PdfObject
{
    internal PdfStream(PdfDictionary dictionary, ReadOnlyMemory<byte> raw, int objectNumber, int generation, ObjectStore? store)
    {
        Dictionary = dictionary;
        Raw = raw;
        ObjectNumber = objectNumber;
        Generation = generation;
        Store = store;
    }

    /// <summary>The stream dictionary.</summary>
    public PdfDictionary Dictionary { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Stream;

    /// <summary>The object number of the stream (0 for inline streams).</summary>
    public int ObjectNumber { get; }

    /// <summary>The generation number of the stream.</summary>
    public int Generation { get; }

    internal ReadOnlyMemory<byte> Raw { get; }

    internal ObjectStore? Store { get; }

    /// <summary>The stream bytes as stored in the file, still encoded and encrypted.</summary>
    public ReadOnlyMemory<byte> GetRawData() => Raw;

    /// <summary>
    /// The stream bytes decrypted and decoded through every filter Hypapdf implements. Decoding stops before an image
    /// filter (DCT, JPX, JBIG2, CCITT), whose encoded bytes are returned as they are.
    /// </summary>
    /// <exception cref="PdfFormatException">The data cannot be decoded or exceeds <see cref="PdfReadOptions.MaxDecodedStreamBytes"/>.</exception>
    public byte[] GetData() => Filters.StreamDecoder.Decode(this, Store);

    /// <inheritdoc/>
    public override string ToString() => $"{Dictionary} stream ({Raw.Length} bytes)";
}
