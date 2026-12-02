using Hypapdf.Internal;

namespace Hypapdf.Text;

/// <summary>A marked-content sequence as the structure tree refers to it: the stream (null for a page's content) and the id.</summary>
internal readonly record struct ContentKey(PdfStream? Stream, int Mcid);

/// <summary>
/// The position of a marked-content sequence in the structure tree: its rank in tree order, and the run it belongs to
/// (consecutive sequences of one block-level structure element).
/// </summary>
internal readonly record struct StructureItem(int Order, int Run);

/// <summary>
/// The marked-content sequences of a tagged PDF in the order of its structure tree, indexed by page. The tree is walked
/// once, iteratively, with a visited set, a depth limit and a budget of entries, so hostile trees (cycles, deep
/// nesting, huge /K arrays) stay linear in the file size.
/// </summary>
internal sealed class StructureTree
{
    public const int MaxDepth = 256;
    public const int MaxEntries = 1_000_000;
    private const int MaxRoleHops = 16;

    /// <summary>
    /// The standard structure types (PDF 1.7 and 2.0) that start a block of their own. Every other type, including
    /// Span, Link, Lbl, LBody, Formula, MathML and unmapped custom types, belongs to the block of its parent.
    /// </summary>
    private static readonly HashSet<string> BlockTypes = new(StringComparer.Ordinal)
    {
        "Document", "DocumentFragment", "Part", "Art", "Sect", "Div", "BlockQuote", "Caption", "TOC", "TOCI", "Index",
        "NonStruct", "Private", "Aside", "Title", "FENote", "P", "H", "H1", "H2", "H3", "H4", "H5", "H6", "L", "LI",
        "Table", "TR", "TH", "TD", "THead", "TBody", "TFoot", "Figure",
    };

    private static readonly HashSet<string> InlineTypes = new(StringComparer.Ordinal)
    {
        "Span", "Quote", "Note", "Reference", "BibEntry", "Code", "Link", "Annot", "Ruby", "RB", "RT", "RP", "Warichu",
        "WT", "WP", "Lbl", "LBody", "Em", "Strong", "Sub", "Formula", "Form",
    };

    private readonly Dictionary<PdfDictionary, Dictionary<ContentKey, StructureItem>> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly ObjectStore _store;
    private readonly PdfDictionary? _roleMap;
    private int _order;
    private int _run = -1;
    private int _lastElement = -1;

    private StructureTree(ObjectStore store, PdfDictionary? roleMap)
    {
        _store = store;
        _roleMap = roleMap;
    }

    /// <summary>The number of marked-content sequences the tree refers to.</summary>
    public int Count => _order;

    /// <summary>
    /// Reads the structure tree of <paramref name="catalog"/>; null if there is none, if <c>/MarkInfo /Suspects</c> is
    /// true, or if the tree cannot be read.
    /// </summary>
    public static StructureTree? Read(PdfDictionary catalog, ObjectStore store)
    {
        try
        {
            if (catalog.GetDictionary("StructTreeRoot") is not { } root || catalog.GetDictionary("MarkInfo")?.GetBoolean("Suspects") == true)
            {
                return null;
            }

            var tree = new StructureTree(store, root.GetDictionary("RoleMap"));
            tree.Walk(root);
            return tree;
        }
        catch (PdfException)
        {
            return null;
        }
    }

    /// <summary>The sequences on <paramref name="page"/> the tree refers to; null if there are none.</summary>
    public IReadOnlyDictionary<ContentKey, StructureItem>? ForPage(PdfDictionary page) => _pages.GetValueOrDefault(page);

    private void Walk(PdfDictionary root)
    {
        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance) { root };
        var stack = new Stack<Entry>();
        var nextElement = 0;
        var entries = 0;
        Push(stack, root.Get("K"), null, -1, 1, entries);
        while (stack.Count > 0 && entries < MaxEntries)
        {
            entries++;
            var entry = stack.Pop();
            switch (_store.Resolve(entry.Value))
            {
                case PdfInteger mcid:
                    Add(entry.Page, null, mcid.Value, entry.Element);
                    break;
                case PdfDictionary node:
                    var type = node.GetName("Type");
                    if (type == "MCR")
                    {
                        Add(node.GetDictionary("Pg") ?? entry.Page, node.GetStream("Stm"), node.GetInteger("MCID", -1), entry.Element);
                    }
                    else if (type != "OBJR" && entry.Depth < MaxDepth && visited.Add(node))
                    {
                        var element = entry.Element >= 0 && IsInline(node.GetName("S")) ? entry.Element : nextElement++;
                        Push(stack, node.Get("K"), node.GetDictionary("Pg") ?? entry.Page, element, entry.Depth + 1, entries);
                    }

                    break;
            }
        }
    }

    private static void Push(Stack<Entry> stack, PdfObject? kids, PdfDictionary? page, int element, int depth, int entries)
    {
        var room = MaxEntries - entries - stack.Count;
        if (kids is null || room <= 0)
        {
            return;
        }

        if (kids is PdfArray array)
        {
            for (var i = Math.Min(array.Count, room) - 1; i >= 0; i--)
            {
                stack.Push(new Entry(array[i], page, element, depth));
            }
        }
        else
        {
            stack.Push(new Entry(kids, page, element, depth));
        }
    }

    private void Add(PdfDictionary? page, PdfStream? stream, long mcid, int element)
    {
        if (page is null || mcid is < 0 or > int.MaxValue)
        {
            return;
        }

        if (!_pages.TryGetValue(page, out var items))
        {
            items = [];
            _pages.Add(page, items);
        }

        if (element != _lastElement)
        {
            _run++;
            _lastElement = element;
        }

        items.TryAdd(new ContentKey(stream, (int)mcid), new StructureItem(_order++, _run));
    }

    private bool IsInline(string? type)
    {
        for (var hops = 0; type is not null && hops < MaxRoleHops; hops++)
        {
            if (BlockTypes.Contains(type))
            {
                return false;
            }

            if (InlineTypes.Contains(type))
            {
                return true;
            }

            type = _roleMap?.GetName(type);
        }

        return true;
    }

    private readonly record struct Entry(PdfObject Value, PdfDictionary? Page, int Element, int Depth);
}

/// <summary>
/// Puts the words of a tagged page in structure order: the words of each run of structure elements, in tree order, are
/// laid out by <see cref="LayoutEngine"/>; the words the tree does not refer to (untagged text, artifacts, annotations)
/// follow, also laid out by position.
/// </summary>
internal static class StructureLayout
{
    /// <summary>Returns the blocks, or null if less than half of the page's non-artifact text is tagged.</summary>
    public static List<PdfTextBlock>? Build(IReadOnlyList<PdfWord> words, IReadOnlyDictionary<ContentKey, StructureItem> items)
    {
        long tagged = 0, total = 0;
        var runs = new Dictionary<int, Run>();
        var rest = new List<PdfWord>();
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            var marked = word.Marked;
            if (marked.Artifact)
            {
                rest.Add(word);
                continue;
            }

            total += word.Text.Length;
            if (marked.HasMcid && items.TryGetValue(new ContentKey(marked.Stream, marked.Mcid), out var item))
            {
                tagged += word.Text.Length;
                if (!runs.TryGetValue(item.Run, out var run))
                {
                    run = new Run(item.Order);
                    runs.Add(item.Run, run);
                }

                run.Add(item.Order, i);
            }
            else
            {
                rest.Add(word);
            }
        }

        if (total == 0 || tagged * 2 < total)
        {
            return null;
        }

        var groups = new List<List<PdfWord>>();
        foreach (var run in runs.Values.OrderBy(r => r.First))
        {
            var runWords = run.Words(words);
            if (groups.Count > 0 && SameLine(groups[^1][^1], runWords[0]))
            {
                groups[^1].AddRange(runWords);
            }
            else
            {
                groups.Add(runWords);
            }
        }

        rest = AttachToLines(groups, rest);
        var structured = new List<PdfTextBlock>();
        foreach (var group in groups)
        {
            structured.AddRange(LayoutEngine.Build(group));
        }

        return rest.Count == 0 ? structured : Merge(structured, LayoutEngine.Build(rest));
    }

    /// <summary>
    /// Moves each untagged word that sits on a baseline of a group (dot leaders, untagged page numbers in a table of
    /// contents) into the first such group; returns the words that are left. Baselines are looked up in buckets of
    /// <see cref="BucketSize"/> units, so the cost is linear in the number of words.
    /// </summary>
    private static List<PdfWord> AttachToLines(List<List<PdfWord>> groups, List<PdfWord> rest)
    {
        if (rest.Count == 0)
        {
            return rest;
        }

        var lines = new Dictionary<(int Rotation, long Bucket), Line>();
        for (var g = 0; g < groups.Count; g++)
        {
            foreach (var word in groups[g])
            {
                var key = LineKey(word, out var start, out var end);
                if (!lines.TryGetValue(key, out var line))
                {
                    lines.Add(key, new Line(g, start, end));
                }
                else if (line.Group == g)
                {
                    line.Extend(start, end);
                }
            }
        }

        var left = new List<PdfWord>();
        foreach (var word in rest)
        {
            var (rotation, bucket) = LineKey(word, out var start, out var end);
            var size = Math.Max(word.FontSize, 0.01);
            var reach = (int)Math.Min(MaxBucketReach, Math.Ceiling(0.5 * size / BucketSize));
            Line? target = null;
            for (var d = 0; d <= reach && target is null; d++)
            {
                if (lines.TryGetValue((rotation, bucket - d), out var below) && below.Touches(start, end, size))
                {
                    target = below;
                }
                else if (d > 0 && lines.TryGetValue((rotation, bucket + d), out var above) && above.Touches(start, end, size))
                {
                    target = above;
                }
            }

            if (target is not null)
            {
                groups[target.Group].Add(word);
                target.Extend(start, end);
            }
            else
            {
                left.Add(word);
            }
        }

        return left;
    }

    private sealed class Line(int group, double start, double end)
    {
        public int Group { get; } = group;

        public double Start { get; private set; } = start;

        public double End { get; private set; } = end;

        public bool Touches(double start, double end, double size) => start <= End + (ColumnGap * size) && end >= Start - (ColumnGap * size);

        public void Extend(double start, double end)
        {
            Start = Math.Min(Start, start);
            End = Math.Max(End, end);
        }
    }

    private const double ColumnGap = 1.5;

    private const double BucketSize = 2;
    private const int MaxBucketReach = 16;

    private static (int Rotation, long Bucket) LineKey(PdfWord word, out double start, out double end)
    {
        var rotation = (int)Math.Round(word.Rotation);
        var angle = rotation * Math.PI / 180;
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        var baseline = (-word.BaselineX * sin) + (word.BaselineY * cos);
        var a = (word.BaselineX * cos) + (word.BaselineY * sin);
        var b = (word.EndX * cos) + (word.EndY * sin);
        (start, end) = (Math.Min(a, b), Math.Max(a, b));
        return (rotation, (long)Math.Round(baseline / BucketSize));
    }

    /// <summary>
    /// True if <paramref name="next"/> continues the line of <paramref name="last"/> (a list label and its body, the
    /// cells of a table row), so that both runs are laid out together.
    /// </summary>
    private static bool SameLine(PdfWord last, PdfWord next)
    {
        if (Math.Abs(last.Rotation - next.Rotation) > 1)
        {
            return false;
        }

        var size = Math.Max(Math.Max(last.FontSize, next.FontSize), 0.01);
        var angle = last.Rotation * Math.PI / 180;
        var dx = next.BaselineX - last.EndX;
        var dy = next.BaselineY - last.EndY;
        var along = (dx * Math.Cos(angle)) + (dy * Math.Sin(angle));
        var across = (dy * Math.Cos(angle)) - (dx * Math.Sin(angle));
        return Math.Abs(across) <= 0.5 * size && along >= -size;
    }

    /// <summary>
    /// Places each block of untagged text (in its own reading order) before the first structured block that starts
    /// lower on the page, so that running headers come first, footers last, and dot leaders stay with their line.
    /// </summary>
    private static List<PdfTextBlock> Merge(List<PdfTextBlock> structured, List<PdfTextBlock> rest)
    {
        var result = new List<PdfTextBlock>(structured.Count + rest.Count);
        var r = 0;
        foreach (var block in structured)
        {
            while (r < rest.Count && rest[r].Bounds.Top > block.Bounds.Top)
            {
                result.Add(rest[r++]);
            }

            result.Add(block);
        }

        while (r < rest.Count)
        {
            result.Add(rest[r++]);
        }

        return result;
    }

    private sealed class Run(int first)
    {
        private readonly List<(int Order, int Index)> _entries = [];

        public int First { get; private set; } = first;

        public void Add(int order, int index)
        {
            _entries.Add((order, index));
            First = Math.Min(First, order);
        }

        public List<PdfWord> Words(IReadOnlyList<PdfWord> words)
        {
            _entries.Sort();
            var result = new List<PdfWord>(_entries.Count);
            foreach (var (_, index) in _entries)
            {
                result.Add(words[index]);
            }

            return result;
        }
    }
}
