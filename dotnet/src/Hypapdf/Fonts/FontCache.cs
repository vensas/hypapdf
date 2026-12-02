using System.Collections.Concurrent;
using Hypapdf.Internal;

namespace Hypapdf.Fonts;

/// <summary>One <see cref="PdfFont"/> per font dictionary of a document, shared by all pages and threads.</summary>
internal sealed class FontCache(ObjectStore store)
{
    private readonly ConcurrentDictionary<PdfDictionary, PdfFont> _fonts = new(ReferenceEqualityComparer.Instance);

    public PdfFont Get(PdfDictionary dict) => _fonts.GetOrAdd(dict, static (d, s) => PdfFont.Create(d, s), store);
}
