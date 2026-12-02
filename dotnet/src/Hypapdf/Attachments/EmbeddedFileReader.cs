using Hypapdf.Internal;

namespace Hypapdf.Attachments;

/// <summary>
/// Collects the embedded files of the /EmbeddedFiles name tree and the catalog's /AF array, and the files attached to
/// pages through file attachment annotations.
/// </summary>
internal static class EmbeddedFileReader
{
    public static IReadOnlyList<PdfEmbeddedFile> Read(PdfDocument document)
    {
        var af = document.Catalog.GetArray("AF");
        var associated = Associated(af);

        var files = new List<PdfEmbeddedFile>();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        foreach (var (name, value) in NameTree.Read(document.Catalog.GetDictionary("Names")?.GetDictionary("EmbeddedFiles")))
        {
            if (value is PdfDictionary spec && seen.Add(spec) && PdfEmbeddedFile.PickPlatformStream(spec) is { } stream)
            {
                files.Add(new PdfEmbeddedFile(name, spec, stream, associated.Contains(spec)));
            }
        }

        if (af is not null)
        {
            for (var i = 0; i < af.Count && i < NameTree.MaxEntries; i++)
            {
                if (af.Get(i) is PdfDictionary spec && seen.Add(spec) && PdfEmbeddedFile.PickPlatformStream(spec) is { } stream)
                {
                    files.Add(new PdfEmbeddedFile(null, spec, stream, isAssociated: true));
                }
            }
        }

        return files;
    }

    public static IReadOnlyList<PdfFileAttachment> ReadPage(PdfPage page)
    {
        if (page.Dictionary.GetArray("Annots") is not { } annots)
        {
            return [];
        }

        HashSet<PdfDictionary>? associated = null;
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var attachments = new List<PdfFileAttachment>();
        for (var i = 0; i < annots.Count; i++)
        {
            if (annots.Get(i) is not PdfDictionary annot || annot.GetName("Subtype") != "FileAttachment" || !seen.Add(annot)
                || annot.GetDictionary("FS") is not { } spec || PdfEmbeddedFile.PickPlatformStream(spec) is not { } stream)
            {
                continue;
            }

            associated ??= Associated(page.Document.Catalog.GetArray("AF"));
            attachments.Add(new PdfFileAttachment(page.Number, annot, new PdfEmbeddedFile(null, spec, stream, associated.Contains(spec))));
        }

        return attachments;
    }

    private static HashSet<PdfDictionary> Associated(PdfArray? af)
    {
        var associated = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        if (af is not null)
        {
            for (var i = 0; i < af.Count && i < NameTree.MaxEntries; i++)
            {
                if (af.Get(i) is PdfDictionary spec)
                {
                    associated.Add(spec);
                }
            }
        }

        return associated;
    }
}
