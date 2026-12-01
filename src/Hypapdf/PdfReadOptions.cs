namespace Hypapdf;

/// <summary>Options for <see cref="PdfDocument"/>. Defaults suit untrusted input.</summary>
public sealed class PdfReadOptions
{
    /// <summary>The user or owner password of an encrypted document. Null tries the empty password.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// Most bytes one stream may decode to (default 256 MiB). Protects against decompression bombs; a stream that
    /// decodes to more raises <see cref="PdfFormatException"/>.
    /// </summary>
    public int MaxDecodedStreamBytes { get; init; } = 256 * 1024 * 1024;

    /// <summary>Most indirect objects a document may declare (default 16 million).</summary>
    public int MaxObjects { get; init; } = 16 * 1024 * 1024;

    /// <summary>Most levels of nested Form XObjects followed during text extraction (default 32).</summary>
    public int MaxFormDepth { get; init; } = 32;

    internal static PdfReadOptions Default { get; } = new();

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxDecodedStreamBytes, 1024, nameof(MaxDecodedStreamBytes));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxObjects, 1, nameof(MaxObjects));
        ArgumentOutOfRangeException.ThrowIfNegative(MaxFormDepth, nameof(MaxFormDepth));
    }
}
