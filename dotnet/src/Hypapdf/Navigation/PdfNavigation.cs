namespace Hypapdf;

/// <summary>How a destination positions the target page in the viewer.</summary>
public enum PdfDestinationFit
{
    /// <summary>Unknown or missing fit type.</summary>
    Unknown,

    /// <summary>/XYZ: the point (<see cref="PdfDestination.Left"/>, <see cref="PdfDestination.Top"/>) at the top left, with a zoom factor.</summary>
    Xyz,

    /// <summary>/Fit: the whole page.</summary>
    Fit,

    /// <summary>/FitH: the page width, with <see cref="PdfDestination.Top"/> at the top.</summary>
    FitHorizontal,

    /// <summary>/FitV: the page height, with <see cref="PdfDestination.Left"/> at the left.</summary>
    FitVertical,

    /// <summary>/FitR: a rectangle.</summary>
    FitRectangle,

    /// <summary>/FitB: the bounding box of the page contents.</summary>
    FitBoundingBox,

    /// <summary>/FitBH: the width of the contents' bounding box.</summary>
    FitBoundingBoxHorizontal,

    /// <summary>/FitBV: the height of the contents' bounding box.</summary>
    FitBoundingBoxVertical,
}

/// <summary>A place in a document: a page and how to show it.</summary>
/// <param name="PageNumber">The 1-based target page in this document (for a remote destination, the page in the other file); 0 if unknown.</param>
/// <param name="Fit">How the page is positioned.</param>
/// <param name="Left">The left coordinate, when the fit type has one.</param>
/// <param name="Top">The top coordinate, when the fit type has one.</param>
/// <param name="Zoom">The zoom factor of an /XYZ destination (null or 0 keeps the current zoom).</param>
public sealed record PdfDestination(int PageNumber, PdfDestinationFit Fit, double? Left, double? Top, double? Zoom);

/// <summary>Where a bookmark or link goes. Exactly one of <see cref="Destination"/> and <see cref="Uri"/> is usually set.</summary>
public abstract class PdfNavigationTarget
{
    private protected PdfNavigationTarget(PdfDestination? destination, string? uri, string? remoteFile, string? destinationName)
    {
        Destination = destination;
        Uri = uri;
        RemoteFile = remoteFile;
        DestinationName = destinationName;
    }

    /// <summary>The target in this document (or in <see cref="RemoteFile"/>), or null.</summary>
    public PdfDestination? Destination { get; }

    /// <summary>The 1-based target page in this document; 0 for URLs, remote files and unresolved destinations.</summary>
    public int PageNumber => RemoteFile is null && Destination is { } d ? d.PageNumber : 0;

    /// <summary>The URL of a URI action, or null.</summary>
    public string? Uri { get; }

    /// <summary>The file of a GoToR (remote go-to) or Launch action, or null.</summary>
    public string? RemoteFile { get; }

    /// <summary>The name of a named destination, when the target was given by name.</summary>
    public string? DestinationName { get; }
}

/// <summary>A bookmark (outline item).</summary>
public sealed class PdfOutlineItem : PdfNavigationTarget
{
    internal PdfOutlineItem(string title, bool isOpen, IReadOnlyList<PdfOutlineItem> children, PdfDestination? destination, string? uri, string? remoteFile, string? destinationName)
        : base(destination, uri, remoteFile, destinationName)
    {
        Title = title;
        IsOpen = isOpen;
        Children = children;
    }

    /// <summary>The text shown for the bookmark.</summary>
    public string Title { get; }

    /// <summary>True if the viewer shows the children expanded.</summary>
    public bool IsOpen { get; }

    /// <summary>The nested bookmarks.</summary>
    public IReadOnlyList<PdfOutlineItem> Children { get; }

    /// <inheritdoc/>
    public override string ToString() => PageNumber > 0 ? $"{Title} (page {PageNumber})" : Uri is not null ? $"{Title} ({Uri})" : Title;
}

/// <summary>A link annotation on a page.</summary>
public sealed class PdfLink : PdfNavigationTarget
{
    internal PdfLink(PdfRectangle bounds, PdfDestination? destination, string? uri, string? remoteFile, string? destinationName)
        : base(destination, uri, remoteFile, destinationName)
    {
        Bounds = bounds;
    }

    /// <summary>The clickable rectangle in the page's user space.</summary>
    public PdfRectangle Bounds { get; }

    /// <inheritdoc/>
    public override string ToString() => Uri ?? (PageNumber > 0 ? $"page {PageNumber}" : DestinationName ?? RemoteFile ?? "link");
}
