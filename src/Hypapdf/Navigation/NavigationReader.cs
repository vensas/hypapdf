namespace Hypapdf.Navigation;

/// <summary>Reads outlines and links, and resolves destinations, named destinations and actions.</summary>
internal sealed class NavigationReader(PdfDocument document)
{
    private const int MaxItems = 100_000;
    private const int MaxNameTreeDepth = 32;

    private readonly Lazy<Dictionary<PdfDictionary, int>> _pageNumbers = new(() =>
    {
        var map = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
        foreach (var page in document.Pages)
        {
            map.TryAdd(page.Dictionary, page.Number);
        }

        return map;
    });

    private readonly Lazy<Dictionary<string, PdfObject>> _namedDestinations = new(() => ReadNamedDestinations(document));

    public IReadOnlyList<PdfOutlineItem> ReadOutlines()
    {
        var first = document.Catalog.GetDictionary("Outlines")?.GetDictionary("First");
        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var count = 0;
        return ReadSiblings(first, visited, ref count, 0);
    }

    public IReadOnlyList<PdfLink> ReadLinks(PdfPage page)
    {
        var annots = page.Dictionary.GetArray("Annots");
        if (annots is null)
        {
            return [];
        }

        var links = new List<PdfLink>();
        for (var i = 0; i < annots.Count; i++)
        {
            if (annots.Get(i) is not PdfDictionary annot || annot.GetName("Subtype") != "Link")
            {
                continue;
            }

            var target = Target(annot);
            links.Add(new PdfLink(PdfRectangle.FromArray(annot.GetArray("Rect")) ?? default, target.Destination, target.Uri, target.RemoteFile, target.Name));
        }

        return links;
    }

    private List<PdfOutlineItem> ReadSiblings(PdfDictionary? item, HashSet<PdfDictionary> visited, ref int count, int depth)
    {
        var items = new List<PdfOutlineItem>();
        while (item is not null && count < MaxItems && depth < 256 && visited.Add(item))
        {
            count++;
            var children = ReadSiblings(item.GetDictionary("First"), visited, ref count, depth + 1);
            var target = Target(item);
            items.Add(new PdfOutlineItem(
                item.GetText("Title") ?? string.Empty,
                item.GetInteger("Count", 0) > 0,
                children,
                target.Destination,
                target.Uri,
                target.RemoteFile,
                target.Name));
            item = item.GetDictionary("Next");
        }

        return items;
    }

    private Resolved Target(PdfDictionary dict)
    {
        if (dict.Get("Dest") is { } dest)
        {
            return ResolveDestination(dest, remote: false);
        }

        var action = dict.GetDictionary("A");
        if (action is null)
        {
            return default;
        }

        switch (action.GetName("S"))
        {
            case "URI":
                return new Resolved(null, UriText(action.Get("URI")), null, null);
            case "GoTo":
                return action.Get("D") is { } d ? ResolveDestination(d, remote: false) : default;
            case "GoToR":
            case "GoToE":
                var remote = ResolveDestination(action.Get("D"), remote: true);
                return remote with { RemoteFile = FileName(action.Get("F")) };
            case "Launch":
                return new Resolved(null, null, FileName(action.Get("F")), null);
            default:
                return default;
        }
    }

    private Resolved ResolveDestination(PdfObject? dest, bool remote)
    {
        string? name = null;
        if (dest is PdfName or PdfString)
        {
            name = dest is PdfName n ? n.Value : ((PdfString)dest).Text;
            if (remote)
            {
                return new Resolved(null, null, null, name);
            }

            dest = _namedDestinations.Value.TryGetValue(name, out var found) ? found : null;
            if (dest is PdfDictionary wrapper)
            {
                dest = wrapper.Get("D");
            }
        }

        if (dest is not PdfArray array || array.Count == 0)
        {
            return new Resolved(null, null, null, name);
        }

        var pageNumber = array.Get(0) switch
        {
            PdfDictionary page when !remote => _pageNumbers.Value.GetValueOrDefault(page),
            { IsNumber: true } index => (int)index.NumberValue + 1,
            _ => 0,
        };

        var fit = (array.Count > 1 ? array.Get(1) as PdfName : null)?.Value switch
        {
            "XYZ" => PdfDestinationFit.Xyz,
            "Fit" => PdfDestinationFit.Fit,
            "FitH" => PdfDestinationFit.FitHorizontal,
            "FitV" => PdfDestinationFit.FitVertical,
            "FitR" => PdfDestinationFit.FitRectangle,
            "FitB" => PdfDestinationFit.FitBoundingBox,
            "FitBH" => PdfDestinationFit.FitBoundingBoxHorizontal,
            "FitBV" => PdfDestinationFit.FitBoundingBoxVertical,
            _ => PdfDestinationFit.Unknown,
        };

        double? Arg(int index) => index < array.Count && array.Get(index) is { IsNumber: true } v ? v.NumberValue : null;
        var (left, top, zoom) = fit switch
        {
            PdfDestinationFit.Xyz => (Arg(2), Arg(3), Arg(4)),
            PdfDestinationFit.FitHorizontal or PdfDestinationFit.FitBoundingBoxHorizontal => (null, Arg(2), null),
            PdfDestinationFit.FitVertical or PdfDestinationFit.FitBoundingBoxVertical => (Arg(2), null, null),
            PdfDestinationFit.FitRectangle => (Arg(2), Arg(5), null),
            _ => ((double?)null, (double?)null, (double?)null),
        };

        return new Resolved(new PdfDestination(pageNumber, fit, left, top, zoom), null, null, name);
    }

    private static string? UriText(PdfObject? value) => value switch
    {
        PdfString s => System.Text.Encoding.UTF8.GetString(s.Bytes).TrimEnd('\0'),
        PdfName n => n.Value,
        _ => null,
    };

    private static string? FileName(PdfObject? spec) => spec switch
    {
        PdfString s => s.Text,
        PdfDictionary d => d.GetText("UF") ?? d.GetText("F") ?? d.GetText("Unix") ?? d.GetText("DOS"),
        _ => null,
    };

    private static Dictionary<string, PdfObject> ReadNamedDestinations(PdfDocument document)
    {
        var map = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        if (document.Catalog.GetDictionary("Names")?.GetDictionary("Dests") is { } tree)
        {
            var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            WalkNameTree(tree, map, visited, 0);
        }

        if (document.Catalog.GetDictionary("Dests") is { } old)
        {
            foreach (var (key, _) in old)
            {
                if (old.Get(key.Value) is { } value)
                {
                    map.TryAdd(key.Value, value);
                }
            }
        }

        return map;
    }

    private static void WalkNameTree(PdfDictionary node, Dictionary<string, PdfObject> map, HashSet<PdfDictionary> visited, int depth)
    {
        if (depth > MaxNameTreeDepth || !visited.Add(node) || map.Count >= MaxItems)
        {
            return;
        }

        if (node.GetArray("Names") is { } names)
        {
            for (var i = 0; i + 1 < names.Count; i += 2)
            {
                if (names.Get(i) is PdfString key)
                {
                    map.TryAdd(key.Text, names.Get(i + 1));
                }
            }
        }

        if (node.GetArray("Kids") is { } kids)
        {
            for (var i = 0; i < kids.Count; i++)
            {
                if (kids.Get(i) is PdfDictionary kid)
                {
                    WalkNameTree(kid, map, visited, depth + 1);
                }
            }
        }
    }

    private readonly record struct Resolved(PdfDestination? Destination, string? Uri, string? RemoteFile, string? Name);
}
