namespace Hypapdf.Internal;

/// <summary>Reads the entries of a name tree in key order, bounded in depth and size and safe against cycles.</summary>
internal static class NameTree
{
    public const int MaxEntries = 100_000;
    private const int MaxDepth = 32;

    public static List<KeyValuePair<string, PdfObject>> Read(PdfDictionary? root)
    {
        var entries = new List<KeyValuePair<string, PdfObject>>();
        if (root is not null)
        {
            Walk(root, entries, new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance), 0);
        }

        return entries;
    }

    private static void Walk(PdfDictionary node, List<KeyValuePair<string, PdfObject>> entries, HashSet<PdfDictionary> visited, int depth)
    {
        if (depth > MaxDepth || !visited.Add(node) || entries.Count >= MaxEntries)
        {
            return;
        }

        if (node.GetArray("Names") is { } names)
        {
            for (var i = 0; i + 1 < names.Count && entries.Count < MaxEntries; i += 2)
            {
                if (names.Get(i) is PdfString key && names.Get(i + 1) is { } value)
                {
                    entries.Add(new KeyValuePair<string, PdfObject>(key.Text, value));
                }
            }
        }

        if (node.GetArray("Kids") is { } kids)
        {
            for (var i = 0; i < kids.Count; i++)
            {
                if (kids.Get(i) is PdfDictionary kid)
                {
                    Walk(kid, entries, visited, depth + 1);
                }
            }
        }
    }
}
