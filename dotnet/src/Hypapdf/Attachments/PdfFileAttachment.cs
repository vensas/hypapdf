namespace Hypapdf;

/// <summary>A file attached to a page through a file attachment annotation (/Subtype /FileAttachment).</summary>
/// <example>
/// <code>
/// foreach (var page in pdf.Pages)
/// {
///     foreach (var attachment in page.GetFileAttachments())
///     {
///         var data = attachment.File.GetData();
///     }
/// }
/// </code>
/// </example>
public sealed class PdfFileAttachment
{
    internal PdfFileAttachment(int pageNumber, PdfDictionary annotation, PdfEmbeddedFile file)
    {
        PageNumber = pageNumber;
        Dictionary = annotation;
        File = file;
        Bounds = PdfRectangle.FromArray(annotation.GetArray("Rect")) ?? default;
        Contents = annotation.GetText("Contents");
    }

    /// <summary>The 1-based number of the page the annotation is on.</summary>
    public int PageNumber { get; }

    /// <summary>The annotation rectangle (/Rect) in the page's user space; empty if the annotation has no valid one.</summary>
    public PdfRectangle Bounds { get; }

    /// <summary>The annotation's text (/Contents), which viewers show as its tooltip or note; null if not given.</summary>
    public string? Contents { get; }

    /// <summary>The attached file, with its name, metadata and contents.</summary>
    public PdfEmbeddedFile File { get; }

    /// <summary>The annotation dictionary, for entries not exposed here.</summary>
    public PdfDictionary Dictionary { get; }

    /// <inheritdoc/>
    public override string ToString() => File.ToString();
}
