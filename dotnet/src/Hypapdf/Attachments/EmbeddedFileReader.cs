using Hypapdf.Internal;

namespace Hypapdf.Attachments;

/// <summary>Collects the embedded files of the /EmbeddedFiles name tree and the catalog's /AF array.</summary>
internal static class EmbeddedFileReader
{
    public static IReadOnlyList<PdfEmbeddedFile> Read(PdfDocument document)
    {
        var associated = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var af = document.Catalog.GetArray("AF");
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
}
