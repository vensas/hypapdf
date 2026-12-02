namespace Hypapdf;

/// <summary>The hybrid e-invoice standard a PDF declares in its XMP metadata.</summary>
public enum PdfInvoiceStandard
{
    /// <summary>No declaration in the XMP metadata; the invoice was found by its usual file name.</summary>
    Unknown,

    /// <summary>ZUGFeRD 1.0 (namespace <c>urn:ferd:pdfa:CrossIndustryDocument:invoice:1p0#</c>).</summary>
    Zugferd1,

    /// <summary>ZUGFeRD 2.0 (namespace <c>urn:zugferd:pdfa:CrossIndustryDocument:invoice:2p0#</c>).</summary>
    Zugferd20,

    /// <summary>
    /// Factur-X, which ZUGFeRD 2.1 and later also use, including their XRechnung profile (namespace
    /// <c>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</c>).
    /// </summary>
    FacturX,
}

/// <summary>
/// The structured invoice of a hybrid PDF invoice (ZUGFeRD, Factur-X, XRechnung): what the XMP metadata declares
/// about it and the embedded file that holds its XML.
/// </summary>
/// <example>
/// <code>
/// if (pdf.ElectronicInvoice?.File is { } file)
/// {
///     var xml = file.GetData();
/// }
/// </code>
/// </example>
public sealed class PdfElectronicInvoice
{
    internal PdfElectronicInvoice(PdfInvoiceStandard standard, string? documentFileName, string? documentType, string? version, string? conformanceLevel, PdfEmbeddedFile? file)
    {
        Standard = standard;
        DocumentFileName = documentFileName;
        DocumentType = documentType;
        Version = version;
        ConformanceLevel = conformanceLevel;
        File = file;
    }

    /// <summary>The standard the XMP metadata declares; <see cref="PdfInvoiceStandard.Unknown"/> if it declares none.</summary>
    public PdfInvoiceStandard Standard { get; }

    /// <summary>True if the XMP metadata declares the invoice; false if it was only found by its usual file name.</summary>
    public bool IsDeclaredInMetadata => Standard != PdfInvoiceStandard.Unknown;

    /// <summary>The file name of the invoice XML that the metadata declares (<c>fx:DocumentFileName</c>), or null.</summary>
    public string? DocumentFileName { get; }

    /// <summary>The declared document type (<c>fx:DocumentType</c>), usually "INVOICE"; null if not declared.</summary>
    public string? DocumentType { get; }

    /// <summary>The declared version of the standard's schema (<c>fx:Version</c>), such as "1.0"; null if not declared.</summary>
    public string? Version { get; }

    /// <summary>
    /// The declared profile (<c>fx:ConformanceLevel</c>), such as "MINIMUM", "BASIC WL", "BASIC", "EN 16931",
    /// "EXTENDED" or "XRECHNUNG"; null if not declared.
    /// </summary>
    public string? ConformanceLevel { get; }

    /// <summary>
    /// The embedded file with the invoice XML: the one the metadata names, else the first with a usual invoice file
    /// name; null if the document has neither.
    /// </summary>
    public PdfEmbeddedFile? File { get; }

    /// <inheritdoc/>
    public override string ToString() => string.Join(' ', new[] { Standard.ToString(), ConformanceLevel, File?.FileName ?? DocumentFileName }.Where(p => !string.IsNullOrEmpty(p)));
}
