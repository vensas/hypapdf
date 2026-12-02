using System.Text;

namespace Hypapdf.Text;

/// <summary>Groups glyphs into words in content order: a word ends at whitespace, a gap, a jump back or a new line.</summary>
internal struct WordSink : IGlyphSink
{
    public readonly bool CollectsImages => false;

    public readonly bool CollectsGlyphs => true;

    public readonly bool CollectsMarkedContent => _collectsMarkedContent;

    public readonly void AddImage(PdfImage image)
    {
    }

    private const int DuplicateWindow = 64;

    private readonly double _wordGap;
    private readonly double _lineGap;
    private readonly bool _dedupe;
    private readonly bool _includeArtifacts;
    private readonly bool _collectsMarkedContent;
    private readonly List<PdfWord> _words;
    private readonly StringBuilder _text;
    private bool _open;
    private double _dirX;
    private double _dirY;
    private double _startX;
    private double _startY;
    private double _endX;
    private double _endY;
    private double _size;
    private PdfRectangle _bounds;
    private string _fontName;
    private MarkedContent _marked;

    /// <param name="options">The text options.</param>
    /// <param name="markedContent">Whether words need their marked content (for the structure tree).</param>
    public WordSink(PdfTextOptions options, bool markedContent)
    {
        _collectsMarkedContent = markedContent || !options.IncludeArtifacts;
        _wordGap = options.WordGapRatio;
        _lineGap = options.LineGapRatio;
        _dedupe = options.RemoveDuplicateGlyphs;
        _includeArtifacts = options.IncludeArtifacts;
        _words = [];
        _text = new StringBuilder();
        _fontName = string.Empty;
    }

    public void Add(in Glyph glyph)
    {
        if (!_includeArtifacts && glyph.Marked.Artifact)
        {
            return;
        }

        if (_open)
        {
            var size = Math.Max(glyph.Size, _size);
            var dx = glyph.X - _endX;
            var dy = glyph.Y - _endY;
            var along = (dx * _dirX) + (dy * _dirY);
            var across = (dy * _dirX) - (dx * _dirY);
            var sameDirection = (glyph.DirectionX * _dirX) + (glyph.DirectionY * _dirY) > 0.99;
            if (!sameDirection || Math.Abs(across) > _lineGap * size || along > _wordGap * size || along < -0.5 * size)
            {
                Flush();
            }
        }

        var text = glyph.Text;
        if (text.Length == 0 || string.IsNullOrWhiteSpace(text))
        {
            Flush();
            return;
        }

        var box = GlyphBox(glyph);
        if (!_open)
        {
            _open = true;
            _dirX = glyph.DirectionX;
            _dirY = glyph.DirectionY;
            _startX = glyph.X;
            _startY = glyph.Y;
            _size = glyph.Size;
            _bounds = box;
            _fontName = glyph.Font.Name;
            _marked = glyph.Marked;
        }
        else
        {
            if (!_marked.HasMcid && glyph.Marked.HasMcid)
            {
                _marked = glyph.Marked;
            }

            _size = Math.Max(_size, glyph.Size);
            _bounds = new PdfRectangle(Math.Min(_bounds.Left, box.Left), Math.Min(_bounds.Bottom, box.Bottom), Math.Max(_bounds.Right, box.Right), Math.Max(_bounds.Top, box.Top));
        }

        _text.Append(text);
        _endX = glyph.EndX;
        _endY = glyph.EndY;
    }

    public List<PdfWord> Finish()
    {
        Flush();
        return _words;
    }

    private static PdfRectangle GlyphBox(in Glyph glyph)
    {
        var nx = -glyph.DirectionY * glyph.Size;
        var ny = glyph.DirectionX * glyph.Size;
        var ascent = glyph.Font.Ascent;
        var descent = glyph.Font.Descent;
        double x1 = glyph.X + (nx * descent), y1 = glyph.Y + (ny * descent);
        double x2 = glyph.X + (nx * ascent), y2 = glyph.Y + (ny * ascent);
        double x3 = glyph.EndX + (nx * descent), y3 = glyph.EndY + (ny * descent);
        double x4 = glyph.EndX + (nx * ascent), y4 = glyph.EndY + (ny * ascent);
        return new PdfRectangle(
            Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)),
            Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)),
            Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)),
            Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
    }

    private void Flush()
    {
        if (!_open)
        {
            return;
        }

        _open = false;
        var text = _text.ToString();
        _text.Clear();
        if (_dedupe && IsDuplicate(text))
        {
            return;
        }

        var rotation = Math.Atan2(_dirY, _dirX) * 180 / Math.PI;
        _words.Add(new PdfWord(text, _bounds, _size, _fontName, Math.Round(rotation, 3), _startX, _startY, _endX, _endY, _marked));
    }

    private readonly bool IsDuplicate(string text)
    {
        var tolerance = _size * 0.15;
        for (var i = _words.Count - 1; i >= Math.Max(0, _words.Count - DuplicateWindow); i--)
        {
            var w = _words[i];
            if (w.Text == text && Math.Abs(w.BaselineX - _startX) <= tolerance && Math.Abs(w.BaselineY - _startY) <= tolerance)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Builds lines and blocks from words and puts the blocks in reading order with a recursive XY cut: columns (vertical
/// gaps through every block) are read left to right, bands (horizontal gaps) top to bottom. Words with other
/// baseline directions are laid out in their own rotated frame.
/// </summary>
internal static class LayoutEngine
{
    private const double RowTolerance = 0.5;
    private const double ColumnGap = 1.5;
    private const double BlockLineSpacing = 2.0;

    public static List<PdfTextBlock> Build(List<PdfWord> words)
    {
        var blocks = new List<PdfTextBlock>();
        foreach (var group in words.GroupBy(w => Quantize(w.Rotation)).OrderByDescending(g => g.Count()))
        {
            var angle = group.Key * Math.PI / 180;
            var frame = new Frame(Math.Cos(angle), Math.Sin(angle));
            var lines = BuildLines(group.Select(w => new FrameWord(w, frame)).ToList());
            var groupBlocks = BuildBlocks(lines);
            foreach (var block in Order(groupBlocks))
            {
                blocks.Add(new PdfTextBlock(block.Lines.Select(l => new PdfTextLine(l.Words.Select(w => w.Word).ToList())).ToList()));
            }
        }

        return blocks;
    }

    private static int Quantize(double rotation)
    {
        var degrees = (int)Math.Round(rotation);
        var nearest = (int)Math.Round(rotation / 90) * 90;
        return Math.Abs(rotation - nearest) < 3 ? ((nearest % 360) + 360) % 360 : ((degrees % 360) + 360) % 360;
    }

    private static List<FrameLine> BuildLines(List<FrameWord> words)
    {
        words.Sort((a, b) => b.Baseline.CompareTo(a.Baseline));
        var lines = new List<FrameLine>();
        var row = new List<FrameWord>();
        var rowBaseline = 0.0;
        var rowSize = 0.0;
        foreach (var word in words)
        {
            if (row.Count > 0 && rowBaseline - word.Baseline > RowTolerance * Math.Min(rowSize, word.Size))
            {
                SplitRow(row, lines);
                row.Clear();
            }

            if (row.Count == 0)
            {
                rowBaseline = word.Baseline;
                rowSize = word.Size;
            }

            row.Add(word);
        }

        SplitRow(row, lines);
        return lines;
    }

    private static void SplitRow(List<FrameWord> row, List<FrameLine> lines)
    {
        if (row.Count == 0)
        {
            return;
        }

        row.Sort((a, b) => a.Left.CompareTo(b.Left));
        var current = new List<FrameWord> { row[0] };
        var reach = row[0].Right;
        for (var i = 1; i < row.Count; i++)
        {
            var size = Math.Max(current[^1].Size, row[i].Size);
            if (row[i].Left - reach > ColumnGap * size)
            {
                lines.Add(new FrameLine(current));
                current = [];
            }

            current.Add(row[i]);
            reach = current.Count == 1 ? row[i].Right : Math.Max(reach, row[i].Right);
        }

        lines.Add(new FrameLine(current));
    }

    private static List<FrameBlock> BuildBlocks(List<FrameLine> lines)
    {
        lines.Sort((a, b) => b.Baseline != a.Baseline ? b.Baseline.CompareTo(a.Baseline) : a.Left.CompareTo(b.Left));
        var blocks = new List<FrameBlock>();
        foreach (var line in lines)
        {
            FrameBlock? best = null;
            var bestDistance = double.MaxValue;
            foreach (var block in blocks)
            {
                var last = block.Lines[^1];
                var distance = last.Baseline - line.Baseline;
                var size = Math.Max(last.Size, line.Size);
                var overlap = Math.Min(last.Right, line.Right) - Math.Max(last.Left, line.Left);
                var similarSize = Math.Max(last.Size, line.Size) <= 1.5 * Math.Min(last.Size, line.Size);
                if (distance > 0 && distance <= BlockLineSpacing * size && overlap > 0 && similarSize && distance < bestDistance)
                {
                    best = block;
                    bestDistance = distance;
                }
            }

            if (best is null)
            {
                blocks.Add(new FrameBlock(line));
            }
            else
            {
                best.Add(line);
            }
        }

        return blocks;
    }

    private static IEnumerable<FrameBlock> Order(List<FrameBlock> blocks)
    {
        if (blocks.Count <= 1)
        {
            return blocks;
        }

        var columns = Split(blocks, b => b.Left, b => b.Right);
        if (columns.Count > 1)
        {
            return columns.SelectMany(Order);
        }

        var bands = Split(blocks, b => -b.Top, b => -b.Bottom);
        if (bands.Count > 1)
        {
            return bands.SelectMany(Order);
        }

        return blocks.OrderByDescending(b => b.Top).ThenBy(b => b.Left);
    }

    /// <summary>Splits blocks at gaps in the projection onto one axis (start to end), in increasing start order.</summary>
    private static List<List<FrameBlock>> Split(List<FrameBlock> blocks, Func<FrameBlock, double> start, Func<FrameBlock, double> end)
    {
        var sorted = blocks.OrderBy(start).ToList();
        var groups = new List<List<FrameBlock>> { new() { sorted[0] } };
        var reach = end(sorted[0]);
        for (var i = 1; i < sorted.Count; i++)
        {
            var b = sorted[i];
            if (start(b) > reach)
            {
                groups.Add([]);
            }

            groups[^1].Add(b);
            reach = Math.Max(reach, end(b));
        }

        return groups;
    }

    private readonly record struct Frame(double Cos, double Sin)
    {
        public double X(double x, double y) => (x * Cos) + (y * Sin);

        public double Y(double x, double y) => (-x * Sin) + (y * Cos);
    }

    private sealed class FrameWord
    {
        public FrameWord(PdfWord word, Frame frame)
        {
            Word = word;
            var start = frame.X(word.BaselineX, word.BaselineY);
            var end = frame.X(word.EndX, word.EndY);
            Left = Math.Min(start, end);
            Right = Math.Max(start, end);
            Baseline = frame.Y(word.BaselineX, word.BaselineY);
            Size = Math.Max(word.FontSize, 0.01);
        }

        public PdfWord Word { get; }

        public double Left { get; }

        public double Right { get; }

        public double Baseline { get; }

        public double Size { get; }
    }

    private sealed class FrameLine(List<FrameWord> words)
    {
        public List<FrameWord> Words { get; } = words;

        public double Left { get; } = words.Min(w => w.Left);

        public double Right { get; } = words.Max(w => w.Right);

        public double Baseline { get; } = words.Max(w => w.Baseline);

        public double Size { get; } = words.Max(w => w.Size);
    }

    private sealed class FrameBlock
    {
        public FrameBlock(FrameLine line)
        {
            Lines.Add(line);
            Left = line.Left;
            Right = line.Right;
            Top = line.Baseline + line.Size;
            Bottom = line.Baseline;
        }

        public List<FrameLine> Lines { get; } = [];

        public double Left { get; private set; }

        public double Right { get; private set; }

        public double Top { get; private set; }

        public double Bottom { get; private set; }

        public void Add(FrameLine line)
        {
            Lines.Add(line);
            Left = Math.Min(Left, line.Left);
            Right = Math.Max(Right, line.Right);
            Top = Math.Max(Top, line.Baseline + line.Size);
            Bottom = Math.Min(Bottom, line.Baseline);
        }
    }
}
