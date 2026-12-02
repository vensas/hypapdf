using System.Text;

namespace Hypapdf.Text;

/// <summary>Builds plain text from glyphs in content order, inserting spaces and line feeds from their positions.</summary>
internal struct TextSink : IGlyphSink
{
    public readonly bool CollectsImages => false;

    public readonly bool CollectsGlyphs => true;

    public readonly bool CollectsMarkedContent => _skipArtifacts;

    public readonly void AddImage(PdfImage image)
    {
    }

    private const int Recent = 256;
    private const int MaxCachedCapacity = 1 << 20;

    [ThreadStatic]
    private static StringBuilder? t_builder;

    [ThreadStatic]
    private static RecentGlyph[]? t_recent;

    private readonly StringBuilder _text;
    private readonly double _wordGap;
    private readonly double _lineGap;
    private readonly RecentGlyph[]? _recent;
    private readonly bool _skipArtifacts;
    private int _recentCount;
    private int _duplicateOf;
    private bool _hasPrevious;
    private double _endX;
    private double _endY;
    private double _size;

    public TextSink(int capacity, PdfTextOptions options)
    {
        _text = t_builder ?? new StringBuilder(Math.Clamp(capacity, 256, 1 << 16));
        t_builder = null;
        _text.Clear();
        _wordGap = options.WordGapRatio;
        _lineGap = options.LineGapRatio;
        _skipArtifacts = !options.IncludeArtifacts;
        _recent = options.RemoveDuplicateGlyphs ? t_recent ?? new RecentGlyph[Recent] : null;
        if (_recent is not null)
        {
            t_recent = null;
        }
        _duplicateOf = -1;
    }

    public void Add(in Glyph glyph)
    {
        if (_skipArtifacts && glyph.Marked.Artifact)
        {
            return;
        }

        var text = glyph.Text;
        if (_hasPrevious)
        {
            var size = Math.Max(glyph.Size, _size);
            var dx = glyph.X - _endX;
            var dy = glyph.Y - _endY;
            var along = (dx * glyph.DirectionX) + (dy * glyph.DirectionY);
            var across = (dy * glyph.DirectionX) - (dx * glyph.DirectionY);
            if (_recent is not null && text.Length > 0 && IsDuplicate(glyph, along, across, size))
            {
                _endX = glyph.EndX;
                _endY = glyph.EndY;
                return;
            }

            if (Math.Abs(across) > _lineGap * size)
            {
                NewLine();
            }
            else if ((along > _wordGap * size || along < -size) && text.Length > 0)
            {
                Space(text);
            }
        }

        if (text.Length == 1)
        {
            _text.Append(text[0]);
        }
        else if (text.Length > 1)
        {
            _text.Append(text);
        }

        if (text.Length > 0)
        {
            if (_recent is not null)
            {
                _recent[_recentCount++ % Recent] = new RecentGlyph(Key(text), glyph.X, glyph.Y);
            }
        }

        _hasPrevious = true;
        _endX = glyph.EndX;
        _endY = glyph.EndY;
        _size = glyph.Size;
    }

    public override readonly string ToString() => _text.ToString();

    /// <summary>Returns the text and keeps the builder for the next page on this thread.</summary>
    public readonly string Finish()
    {
        var text = _text.ToString();
        if (_text.Capacity <= MaxCachedCapacity)
        {
            t_builder = _text;
        }

        if (_recent is not null)
        {
            t_recent = _recent;
        }

        return text;
    }

    /// <summary>
    /// A glyph drawn again at (almost) the position of a recent one with the same text, as done to fake bold. The search
    /// starts only when the pen jumps back or off the line, then follows the earlier run glyph by glyph.
    /// </summary>
    private bool IsDuplicate(in Glyph glyph, double along, double across, double size)
    {
        var tolerance = size * 0.15;
        var recent = _recent!;
        if (_duplicateOf >= 0 && _duplicateOf < _recentCount && _recentCount - _duplicateOf <= Recent)
        {
            ref var candidate = ref recent[_duplicateOf % Recent];
            if (Matches(candidate, glyph, tolerance))
            {
                _duplicateOf++;
                return true;
            }
        }

        _duplicateOf = -1;
        if (along >= -tolerance && Math.Abs(across) <= tolerance)
        {
            return false;
        }

        var oldest = Math.Max(0, _recentCount - Recent);
        for (var i = _recentCount - 1; i >= oldest; i--)
        {
            if (Matches(recent[i % Recent], glyph, tolerance))
            {
                _duplicateOf = i + 1;
                return true;
            }
        }

        return false;
    }

    private static bool Matches(in RecentGlyph candidate, in Glyph glyph, double tolerance) =>
        candidate.Key == Key(glyph.Text) && Math.Abs(candidate.X - glyph.X) <= tolerance && Math.Abs(candidate.Y - glyph.Y) <= tolerance;

    private static int Key(string text) => text.Length == 1 ? text[0] : text.GetHashCode(StringComparison.Ordinal) | int.MinValue;

    private readonly void NewLine()
    {
        var n = _text.Length;
        while (n > 0 && _text[n - 1] == ' ')
        {
            n--;
        }

        _text.Length = n;
        if (n > 0 && _text[n - 1] != '\n')
        {
            _text.Append('\n');
        }
    }

    private readonly void Space(string next)
    {
        var n = _text.Length;
        if (n == 0 || char.IsWhiteSpace(_text[n - 1]) || char.IsWhiteSpace(next[0]))
        {
            return;
        }

        _text.Append(' ');
    }

    private readonly record struct RecentGlyph(int Key, double X, double Y);
}

/// <summary>Collects every glyph as a <see cref="PdfLetter"/>.</summary>
internal struct LetterSink : IGlyphSink
{
    public readonly bool CollectsImages => false;

    public readonly bool CollectsGlyphs => true;

    public readonly bool CollectsMarkedContent => false;

    public readonly void AddImage(PdfImage image)
    {
    }

    private List<PdfLetter>? _letters;

    public readonly IReadOnlyList<PdfLetter> Letters => (IReadOnlyList<PdfLetter>?)_letters ?? [];

    public void Add(in Glyph glyph)
    {
        (_letters ??= []).Add(new PdfLetter(glyph.Text, glyph.X, glyph.Y, glyph.EndX, glyph.EndY, glyph.Size, glyph.Font.Name));
    }
}

/// <summary>Discards glyphs; used to measure the interpreter alone.</summary>
internal struct NullSink : IGlyphSink
{
    public readonly bool CollectsImages => false;

    public readonly bool CollectsGlyphs => true;

    public readonly bool CollectsMarkedContent => false;

    public readonly void AddImage(PdfImage image)
    {
    }

    public int Count;

    public void Add(in Glyph glyph) => Count++;
}

/// <summary>Collects the images drawn on a page; ignores text.</summary>
internal struct ImageSink : IGlyphSink
{
    private List<PdfImage>? _images;

    public readonly bool CollectsImages => true;

    public readonly bool CollectsGlyphs => false;

    public readonly bool CollectsMarkedContent => false;

    public readonly IReadOnlyList<PdfImage> Images => (IReadOnlyList<PdfImage>?)_images ?? [];

    public readonly void Add(in Glyph glyph)
    {
    }

    public void AddImage(PdfImage image) => (_images ??= []).Add(image);
}
