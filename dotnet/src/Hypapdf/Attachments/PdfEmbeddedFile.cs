namespace Hypapdf;

/// <summary>How an associated file relates to the document (/AFRelationship, PDF 2.0 and PDF/A-3).</summary>
public enum PdfFileRelationship
{
    /// <summary>/Unspecified, missing or an unknown value.</summary>
    Unspecified,

    /// <summary>/Source: the original content the document was created from.</summary>
    Source,

    /// <summary>/Data: data the document's content is derived from, such as a table's values.</summary>
    Data,

    /// <summary>/Alternative: another representation of the content, such as the XML of a ZUGFeRD or Factur-X invoice.</summary>
    Alternative,

    /// <summary>/Supplement: a supplemental representation of the original source or data.</summary>
    Supplement,

    /// <summary>/EncryptedPayload: an encrypted payload document.</summary>
    EncryptedPayload,

    /// <summary>/FormData: the data of a form submission.</summary>
    FormData,

    /// <summary>/Schema: a schema definition for the document or an object in it.</summary>
    Schema,
}

/// <summary>
/// A file embedded in the document: an entry of the /EmbeddedFiles name tree, a file associated with the document
/// (the catalog's /AF array, as PDF/A-3 and ZUGFeRD/Factur-X use it), or the file of a file attachment annotation
/// (<see cref="PdfFileAttachment.File"/>).
/// </summary>
/// <example>
/// <code>
/// var invoice = pdf.GetEmbeddedFile("factur-x.xml") ?? pdf.GetEmbeddedFile("zugferd-invoice.xml") ?? pdf.GetEmbeddedFile("xrechnung.xml");
/// var xml = invoice?.GetData();
/// </code>
/// </example>
public sealed class PdfEmbeddedFile
{
    private readonly PdfStream _stream;

    internal PdfEmbeddedFile(string? name, PdfDictionary specification, PdfStream stream, bool isAssociated)
    {
        Name = name;
        FileSpecification = specification;
        _stream = stream;
        IsAssociatedWithDocument = isAssociated;
        FileName = SafeFileName(PickPlatformText(specification) ?? name);
        Description = specification.GetText("Desc");
        Relationship = specification.GetName("AFRelationship") switch
        {
            "Source" => PdfFileRelationship.Source,
            "Data" => PdfFileRelationship.Data,
            "Alternative" => PdfFileRelationship.Alternative,
            "Supplement" => PdfFileRelationship.Supplement,
            "EncryptedPayload" => PdfFileRelationship.EncryptedPayload,
            "FormData" => PdfFileRelationship.FormData,
            "Schema" => PdfFileRelationship.Schema,
            _ => PdfFileRelationship.Unspecified,
        };
        var dict = stream.Dictionary;
        MimeType = dict.GetName("Subtype");
        var parameters = dict.GetDictionary("Params");
        if (parameters is not null)
        {
            var size = parameters.GetInteger("Size", -1);
            Size = size >= 0 ? size : null;
            CreationDate = PdfDocumentInfo.ParseDate(parameters.GetText("CreationDate"));
            ModificationDate = PdfDocumentInfo.ParseDate(parameters.GetText("ModDate"));
            Checksum = (parameters.Get("CheckSum") as PdfString)?.Bytes;
        }
    }

    /// <summary>The key in the /EmbeddedFiles name tree, or null for a file that is only listed in the catalog's /AF or attached to a page.</summary>
    public string? Name { get; }

    /// <summary>
    /// The file name (/UF, else /F) without any directory part, so that it cannot point outside a target directory;
    /// empty if the document gives no usable name. The name comes from the file, so check it before writing to disk.
    /// </summary>
    public string FileName { get; }

    /// <summary>The description (/Desc), or null.</summary>
    public string? Description { get; }

    /// <summary>The MIME type of the embedded stream (/Subtype), such as "text/xml" or "application/pdf"; null if not given.</summary>
    public string? MimeType { get; }

    /// <summary>How the file relates to the document (/AFRelationship).</summary>
    public PdfFileRelationship Relationship { get; }

    /// <summary>True if the catalog's /AF array lists the file, which PDF/A-3 requires for ZUGFeRD and Factur-X invoices.</summary>
    public bool IsAssociatedWithDocument { get; }

    /// <summary>The uncompressed size the document declares (/Params /Size), or null. <see cref="GetData"/> may return a different length.</summary>
    public long? Size { get; }

    /// <summary>The file's creation date (/Params /CreationDate), or null.</summary>
    public DateTimeOffset? CreationDate { get; }

    /// <summary>The file's modification date (/Params /ModDate), or null.</summary>
    public DateTimeOffset? ModificationDate { get; }

    /// <summary>The MD5 checksum the document declares (/Params /CheckSum), or null. It is not verified.</summary>
    public byte[]? Checksum { get; }

    /// <summary>The file specification dictionary, for entries not exposed here.</summary>
    public PdfDictionary FileSpecification { get; }

    /// <summary>The embedded file stream.</summary>
    public PdfStream Stream => _stream;

    /// <summary>The file's contents, decrypted and decoded.</summary>
    /// <exception cref="PdfFormatException">The data cannot be decoded or exceeds <see cref="PdfReadOptions.MaxDecodedStreamBytes"/>.</exception>
    /// <exception cref="PdfEncryptedException">The embedded files are encrypted with a password that was not given.</exception>
    public byte[] GetData() => Filters.StreamDecoder.DecodeEmbeddedFile(_stream, _stream.Store);

    /// <inheritdoc/>
    public override string ToString() => MimeType is null ? FileName : $"{FileName} ({MimeType})";

    internal static PdfStream? PickPlatformStream(PdfDictionary specification) =>
        specification.GetDictionary("EF") is { } ef
            ? ef.GetStream("UF") ?? ef.GetStream("F") ?? ef.GetStream("Unix") ?? ef.GetStream("Mac") ?? ef.GetStream("DOS")
            : null;

    private static string? PickPlatformText(PdfDictionary specification) =>
        specification.GetText("UF") ?? specification.GetText("F") ?? specification.GetText("Unix") ?? specification.GetText("Mac") ?? specification.GetText("DOS");

    private static string SafeFileName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var trimmed = name[(name.LastIndexOfAny(['/', '\\', ':']) + 1)..].Trim();
        if (trimmed is "." or "..")
        {
            return string.Empty;
        }

        return string.Create(trimmed.Length, trimmed, static (chars, source) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = char.IsControl(source[i]) ? '_' : source[i];
            }
        });
    }
}
