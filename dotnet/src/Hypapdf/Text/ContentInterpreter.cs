using Hypapdf.Filters;
using Hypapdf.Fonts;
using Hypapdf.Internal;

namespace Hypapdf.Text;

internal readonly struct Glyph
{
    public readonly string Text;
    public readonly double X;
    public readonly double Y;
    public readonly double EndX;
    public readonly double EndY;
    public readonly double Size;
    public readonly double DirectionX;
    public readonly double DirectionY;
    public readonly PdfFont Font;
    public readonly MarkedContent Marked;

    public Glyph(string text, double x, double y, double endX, double endY, double size, double directionX, double directionY, PdfFont font, MarkedContent marked)
    {
        Text = text;
        X = x;
        Y = y;
        EndX = endX;
        EndY = endY;
        Size = size;
        DirectionX = directionX;
        DirectionY = directionY;
        Font = font;
        Marked = marked;
    }
}

/// <summary>
/// The marked-content sequence a glyph belongs to: the innermost marked-content id with the stream it is scoped to (null
/// for the page's content, else the Form XObject), and whether an enclosing sequence is an /Artifact.
/// </summary>
internal readonly record struct MarkedContent(PdfStream? Stream, int Mcid, bool Artifact)
{
    public static MarkedContent None => new(null, -1, false);

    public bool HasMcid => Mcid >= 0;
}

internal interface IGlyphSink
{
    /// <summary>True if the sink wants images (<see cref="AddImage"/>); otherwise image data is skipped unparsed.</summary>
    bool CollectsImages { get; }

    /// <summary>True if the sink wants glyphs; otherwise text-showing operators are skipped.</summary>
    bool CollectsGlyphs { get; }

    /// <summary>True if the sink reads <see cref="Glyph.Marked"/>; otherwise marked-content operators are skipped.</summary>
    bool CollectsMarkedContent { get; }

    void Add(in Glyph glyph);

    void AddImage(PdfImage image);
}

/// <summary>
/// Runs the text-related operators of a content stream (graphics state, text state, text showing and Form XObjects)
/// and reports every glyph with its position to a sink. Everything else, including inline image data, is skipped.
/// </summary>
internal sealed class ContentInterpreter<TSink>
    where TSink : struct, IGlyphSink
{
    private const int MaxOperands = 1 << 16;
    private const int MaxStateDepth = 1024;

    private const int MaxSpareOperands = 1024;
    private const int MaxSpareScratch = 1 << 16;

    [ThreadStatic]
    private static ContentInterpreter<TSink>? t_spare;

    private readonly List<State> _stack = [];
    private readonly Stack<Operand[]> _spareOperands = new();
    private ObjectStore _store = null!;
    private FontCache _fonts = null!;
    private int _maxFormDepth;
    private readonly HashSet<PdfStream> _activeForms = new(ReferenceEqualityComparer.Instance);
    private Operand[] _operands = new Operand[64];
    private int _count;
    private byte[] _scratch = new byte[256];
    private State _state;
    private Matrix _tm = Matrix.Identity;
    private Matrix _tlm = Matrix.Identity;
    private readonly List<FontLookup> _fontLookups = [];
    private readonly List<MarkedContent> _marked = [];
    private int _markedBase;
    private int _markedOverflow;
    private MarkedContent _current = MarkedContent.None;
    private PdfStream? _contentStream;

    public ContentInterpreter(PdfDocument document) => Reset(document);

    private ContentInterpreter()
    {
    }

    /// <summary>An interpreter for <paramref name="document"/>, reusing the one this thread returned last; give it back with <see cref="Return"/>.</summary>
    public static ContentInterpreter<TSink> Rent(PdfDocument document)
    {
        var interpreter = t_spare ?? new ContentInterpreter<TSink>();
        t_spare = null;
        interpreter.Reset(document);
        return interpreter;
    }

    /// <summary>Keeps this interpreter for the next <see cref="Rent"/> on this thread, without references to the document.</summary>
    public void Return()
    {
        _store = null!;
        _fonts = null!;
        _state = State.Initial;
        _fontLookups.Clear();
        _activeForms.Clear();
        _stack.Clear();
        ResetMarkedContent();
        _count = 0;
        if (_operands.Length <= MaxSpareOperands && _scratch.Length <= MaxSpareScratch)
        {
            t_spare = this;
        }
    }

    private void Reset(PdfDocument document)
    {
        _store = document.Store;
        _fonts = document.Fonts;
        _maxFormDepth = document.Store.Options.MaxFormDepth;
        _state = State.Initial;
        _tm = Matrix.Identity;
        _tlm = Matrix.Identity;
        ResetMarkedContent();
    }

    private void ResetMarkedContent()
    {
        _marked.Clear();
        _markedBase = 0;
        _markedOverflow = 0;
        _current = MarkedContent.None;
        _contentStream = null;
    }

    private enum OperandKind : byte
    {
        Number,
        Name,
        String,
        HexString,
        ArrayStart,
        ArrayEnd,
        Dictionary,
    }

    public void Run(ReadOnlyMemory<byte> content, PdfDictionary resources, ref TSink sink) => Run(content.Span, resources, ref sink, 0);

    private void Run(ReadOnlySpan<byte> data, PdfDictionary resources, ref TSink sink, int depth)
    {
        var lexer = new Lexer(data);
        _count = 0;
        while (true)
        {
            var kind = lexer.Next();
            switch (kind)
            {
                case TokenKind.End:
                    return;
                case TokenKind.Integer:
                case TokenKind.Real:
                    Push(OperandKind.Number, lexer.Number, 0, 0);
                    continue;
                case TokenKind.Name:
                    Push(OperandKind.Name, 0, lexer.TokenStart, lexer.TokenLength);
                    continue;
                case TokenKind.String:
                    Push(OperandKind.String, 0, lexer.TokenStart, lexer.TokenLength);
                    continue;
                case TokenKind.HexString:
                    Push(OperandKind.HexString, 0, lexer.TokenStart, lexer.TokenLength);
                    continue;
                case TokenKind.ArrayStart:
                    Push(OperandKind.ArrayStart, 0, 0, 0);
                    continue;
                case TokenKind.ArrayEnd:
                    Push(OperandKind.ArrayEnd, 0, 0, 0);
                    continue;
                case TokenKind.DictStart:
                {
                    var dictStart = lexer.TokenStart;
                    SkipDictionary(ref lexer);
                    Push(OperandKind.Dictionary, 0, dictStart, lexer.Position - dictStart);
                    continue;
                }

                case TokenKind.Keyword:
                    Execute(ref lexer, data, resources, ref sink, depth);
                    _count = 0;
                    continue;
                default:
                    continue;
            }
        }
    }

    private void Push(OperandKind kind, double number, int start, int length)
    {
        if (_count == _operands.Length)
        {
            if (_count >= MaxOperands)
            {
                return;
            }

            Array.Resize(ref _operands, _count * 2);
        }

        _operands[_count++] = new Operand(kind, number, start, length);
    }

    private static void SkipDictionary(ref Lexer lexer)
    {
        var depth = 1;
        while (depth > 0)
        {
            switch (lexer.Next())
            {
                case TokenKind.End:
                    return;
                case TokenKind.DictStart:
                    depth++;
                    break;
                case TokenKind.DictEnd:
                    depth--;
                    break;
            }
        }
    }

    private double Num(int index) => (uint)index < (uint)_count && _operands[index].Kind == OperandKind.Number ? _operands[index].Number : 0;

    private bool HasNumbers(int n)
    {
        if (_count < n)
        {
            return false;
        }

        for (var i = _count - n; i < _count; i++)
        {
            if (_operands[i].Kind != OperandKind.Number)
            {
                return false;
            }
        }

        return true;
    }

    private void Execute(ref Lexer lexer, ReadOnlySpan<byte> data, PdfDictionary resources, ref TSink sink, int depth)
    {
        var op = lexer.Token;
        var b = _count - 1;
        switch (op.Length)
        {
            case 1:
                switch (op[0])
                {
                    case (byte)'q':
                        if (_stack.Count < MaxStateDepth)
                        {
                            _stack.Add(_state);
                        }

                        return;
                    case (byte)'Q':
                        if (_stack.Count > 0)
                        {
                            _state = _stack[^1];
                            _stack.RemoveAt(_stack.Count - 1);
                        }

                        return;
                    case (byte)'\'':
                        NextLine();
                        ShowLast(data, ref sink);
                        return;
                    case (byte)'"':
                        if (_count >= 3)
                        {
                            _state.WordSpacing = Num(b - 2);
                            _state.CharSpacing = Num(b - 1);
                        }

                        NextLine();
                        ShowLast(data, ref sink);
                        return;
                }

                return;
            case 2:
                ExecuteTwo(op[0], op[1], ref lexer, data, resources, ref sink, depth);
                return;
            case 3 when sink.CollectsMarkedContent:
                if (op.SequenceEqual("BDC"u8))
                {
                    BeginMarkedContent(data, resources, withProperties: true);
                }
                else if (op.SequenceEqual("BMC"u8))
                {
                    BeginMarkedContent(data, resources, withProperties: false);
                }
                else if (op.SequenceEqual("EMC"u8))
                {
                    EndMarkedContent();
                }

                return;
        }
    }

    private void BeginMarkedContent(ReadOnlySpan<byte> data, PdfDictionary resources, bool withProperties)
    {
        if (_marked.Count - _markedBase >= MaxStateDepth)
        {
            _markedOverflow++;
            return;
        }

        _marked.Add(_current);
        var tagAt = withProperties ? _count - 2 : _count - 1;
        var artifact = _current.Artifact
            || ((uint)tagAt < (uint)_count && _operands[tagAt].Kind == OperandKind.Name && data.Slice(_operands[tagAt].Start, _operands[tagAt].Length).SequenceEqual("Artifact"u8));
        var mcid = -1;
        if (withProperties && _count >= 1)
        {
            var properties = _operands[_count - 1];
            if (properties.Kind == OperandKind.Dictionary)
            {
                mcid = InlineMcid(data.Slice(properties.Start, properties.Length));
            }
            else if (properties.Kind == OperandKind.Name)
            {
                var name = _store.Names.InternEscaped(data.Slice(properties.Start, properties.Length));
                var value = resources.GetDictionary("Properties")?.GetDictionary(name.Value)?.GetInteger("MCID", -1) ?? -1;
                mcid = value is >= 0 and <= int.MaxValue ? (int)value : -1;
            }
        }

        _current = mcid >= 0 ? new MarkedContent(_contentStream, mcid, artifact) : _current with { Artifact = artifact };
    }

    private void EndMarkedContent()
    {
        if (_markedOverflow > 0)
        {
            _markedOverflow--;
        }
        else if (_marked.Count > _markedBase)
        {
            _current = _marked[^1];
            _marked.RemoveAt(_marked.Count - 1);
        }
    }

    /// <summary>The /MCID entry of an inline property dictionary (nested dictionaries are skipped); -1 if there is none.</summary>
    private static int InlineMcid(ReadOnlySpan<byte> dictionary)
    {
        var lexer = new Lexer(dictionary);
        var depth = 0;
        var afterKey = false;
        while (true)
        {
            switch (lexer.Next())
            {
                case TokenKind.End:
                    return -1;
                case TokenKind.DictStart:
                    depth++;
                    afterKey = false;
                    continue;
                case TokenKind.DictEnd:
                    depth--;
                    if (depth <= 0)
                    {
                        return -1;
                    }

                    afterKey = false;
                    continue;
                case TokenKind.Name when depth == 1:
                    afterKey = !afterKey && lexer.Token.SequenceEqual("MCID"u8);
                    continue;
                case TokenKind.Integer when afterKey:
                    return lexer.IntValue is >= 0 and <= int.MaxValue ? (int)lexer.IntValue : -1;
                default:
                    afterKey = false;
                    continue;
            }
        }
    }

    private void ExecuteTwo(byte c0, byte c1, ref Lexer lexer, ReadOnlySpan<byte> data, PdfDictionary resources, ref TSink sink, int depth)
    {
        var b = _count - 1;
        switch (c0)
        {
            case (byte)'T':
                switch (c1)
                {
                    case (byte)'j':
                        ShowLast(data, ref sink);
                        return;
                    case (byte)'J':
                        ShowArray(data, ref sink);
                        return;
                    case (byte)'d':
                        if (HasNumbers(2))
                        {
                            MoveText(Num(b - 1), Num(b));
                        }

                        return;
                    case (byte)'D':
                        if (HasNumbers(2))
                        {
                            _state.Leading = -Num(b);
                            MoveText(Num(b - 1), Num(b));
                        }

                        return;
                    case (byte)'m':
                        if (HasNumbers(6))
                        {
                            _tm = new Matrix(Num(b - 5), Num(b - 4), Num(b - 3), Num(b - 2), Num(b - 1), Num(b));
                            _tlm = _tm;
                        }

                        return;
                    case (byte)'*':
                        NextLine();
                        return;
                    case (byte)'f':
                        if (_count >= 2 && _operands[b - 1].Kind == OperandKind.Name)
                        {
                            SetFont(data.Slice(_operands[b - 1].Start, _operands[b - 1].Length), resources);
                            _state.FontSize = Num(b);
                        }

                        return;
                    case (byte)'c':
                        _state.CharSpacing = Num(b);
                        return;
                    case (byte)'w':
                        _state.WordSpacing = Num(b);
                        return;
                    case (byte)'z':
                        _state.HorizontalScale = Num(b) / 100;
                        return;
                    case (byte)'L':
                        _state.Leading = Num(b);
                        return;
                    case (byte)'s':
                        _state.Rise = Num(b);
                        return;
                }

                return;
            case (byte)'B' when c1 == 'T':
                _tm = Matrix.Identity;
                _tlm = Matrix.Identity;
                return;
            case (byte)'B' when c1 == 'I':
                InlineImage(ref lexer, data, resources, ref sink);
                return;
            case (byte)'c' when c1 == 'm':
                if (HasNumbers(6))
                {
                    var m = new Matrix(Num(b - 5), Num(b - 4), Num(b - 3), Num(b - 2), Num(b - 1), Num(b));
                    _state.Ctm = m.Multiply(_state.Ctm);
                }

                return;
            case (byte)'D' when c1 == 'o':
                if (_count >= 1 && _operands[b].Kind == OperandKind.Name)
                {
                    DrawXObject(data.Slice(_operands[b].Start, _operands[b].Length), resources, ref sink, depth);
                }

                return;
        }
    }

    private void SetFont(ReadOnlySpan<byte> name, PdfDictionary resources)
    {
        foreach (var entry in _fontLookups)
        {
            if (ReferenceEquals(entry.Resources, resources) && name.SequenceEqual(entry.Name))
            {
                _state.Font = entry.Font;
                return;
            }
        }

        var fontName = _store.Names.InternEscaped(name);
        var dict = resources.GetDictionary(PdfName.Font)?.GetDictionary(fontName);
        var font = dict is null ? PdfFont.Fallback : _fonts.Get(dict);
        if (_fontLookups.Count >= 64)
        {
            _fontLookups.Clear();
        }

        _fontLookups.Add(new FontLookup(resources, name.ToArray(), font));
        _state.Font = font;
    }

    private void MoveText(double tx, double ty)
    {
        _tlm = _tlm.Translate(tx, ty);
        _tm = _tlm;
    }

    private void NextLine() => MoveText(0, -_state.Leading);

    private void ShowLast(ReadOnlySpan<byte> data, ref TSink sink)
    {
        if (_count == 0)
        {
            return;
        }

        var operand = _operands[_count - 1];
        if (operand.Kind is OperandKind.String or OperandKind.HexString)
        {
            ShowString(StringBytes(data, operand), ref sink);
        }
    }

    private void ShowArray(ReadOnlySpan<byte> data, ref TSink sink)
    {
        var start = -1;
        for (var i = _count - 1; i >= 0; i--)
        {
            if (_operands[i].Kind == OperandKind.ArrayStart)
            {
                start = i;
                break;
            }
        }

        if (start < 0)
        {
            return;
        }

        var font = _state.Font ?? PdfFont.Fallback;
        for (var i = start + 1; i < _count; i++)
        {
            var operand = _operands[i];
            switch (operand.Kind)
            {
                case OperandKind.Number:
                    var adjust = -operand.Number / 1000 * _state.FontSize;
                    _tm = font.Vertical ? _tm.Translate(0, adjust) : _tm.Translate(adjust * _state.HorizontalScale, 0);
                    break;
                case OperandKind.String:
                case OperandKind.HexString:
                    ShowString(StringBytes(data, operand), ref sink);
                    break;
                case OperandKind.ArrayEnd:
                    return;
            }
        }
    }

    private ReadOnlySpan<byte> StringBytes(ReadOnlySpan<byte> data, Operand operand)
    {
        var raw = data.Slice(operand.Start, operand.Length);
        if (operand.Kind == OperandKind.String)
        {
            if (raw.IndexOfAny((byte)'\\', (byte)'\r') < 0)
            {
                return raw;
            }

            EnsureScratch(raw.Length);
            return _scratch.AsSpan(0, Lexer.DecodeLiteral(raw, _scratch));
        }

        EnsureScratch((raw.Length + 1) / 2);

        var n = 0;
        var high = -1;
        foreach (var c in raw)
        {
            var v = Chars.HexValue(c);
            if (v < 0)
            {
                continue;
            }

            if (high < 0)
            {
                high = v;
            }
            else
            {
                _scratch[n++] = (byte)((high << 4) | v);
                high = -1;
            }
        }

        if (high >= 0)
        {
            _scratch[n++] = (byte)(high << 4);
        }

        return _scratch.AsSpan(0, n);
    }

    private void EnsureScratch(int length)
    {
        if (_scratch.Length < length)
        {
            _scratch = new byte[Math.Max(_scratch.Length * 2, length)];
        }
    }

    private void ShowString(ReadOnlySpan<byte> bytes, ref TSink sink)
    {
        if (bytes.IsEmpty || !sink.CollectsGlyphs)
        {
            return;
        }

        var font = _state.Font ?? PdfFont.Fallback;
        var fontSize = _state.FontSize;
        var hScale = _state.HorizontalScale;
        var m = _tm.Multiply(_state.Ctm);
        var size = Math.Abs(fontSize) * font.SizeScale * Math.Sqrt((m.C * m.C) + (m.D * m.D));
        double dirX, dirY;
        if (font.Vertical)
        {
            var len = Math.Sqrt((m.C * m.C) + (m.D * m.D));
            (dirX, dirY) = len > 0 ? (-m.C / len, -m.D / len) : (0, -1);
        }
        else
        {
            var len = Math.Sqrt((m.A * m.A) + (m.B * m.B));
            (dirX, dirY) = len > 0 ? (m.A / len, m.B / len) : (1, 0);
            if (fontSize * hScale < 0)
            {
                dirX = -dirX;
                dirY = -dirY;
            }
        }

        var rise = _state.Rise;
        var charSpacing = _state.CharSpacing;
        var wordSpacing = _state.WordSpacing;
        var tx = 0.0;
        var ty = 0.0;
        if (!font.Composite)
        {
            var widths = font.SimpleWidths;
            var unicode = font.SimpleUnicode;
            var baseX = (m.C * rise) + m.E;
            var baseY = (m.D * rise) + m.F;
            foreach (var code in bytes)
            {
                var x = (m.A * tx) + baseX;
                var y = (m.B * tx) + baseY;
                tx += ((widths[code] * fontSize) + charSpacing + (code == 32 ? wordSpacing : 0)) * hScale;
                sink.Add(new Glyph(unicode[code] ?? string.Empty, x, y, (m.A * tx) + baseX, (m.B * tx) + baseY, size, dirX, dirY, font, _current));
            }

            _tm = _tm.Translate(tx, 0);
            return;
        }

        var pos = 0;
        while (pos < bytes.Length)
        {
            var code = font.NextCode(bytes, ref pos, out var length);
            var spacing = charSpacing + (length == 1 && code == 32 ? wordSpacing : 0);
            var x = (m.A * tx) + (m.C * (ty + rise)) + m.E;
            var y = (m.B * tx) + (m.D * (ty + rise)) + m.F;
            if (font.Vertical)
            {
                ty += spacing - fontSize;
            }
            else
            {
                tx += ((font.Width(code) * fontSize) + spacing) * hScale;
            }

            var endX = (m.A * tx) + (m.C * (ty + rise)) + m.E;
            var endY = (m.B * tx) + (m.D * (ty + rise)) + m.F;
            sink.Add(new Glyph(font.ToUnicode(code), x, y, endX, endY, size, dirX, dirY, font, _current));
        }

        _tm = _tm.Translate(tx, ty);
    }

    private void DrawXObject(ReadOnlySpan<byte> name, PdfDictionary resources, ref TSink sink, int depth)
    {
        if (depth >= _maxFormDepth)
        {
            return;
        }

        var xobjectName = _store.Names.InternEscaped(name);
        if (resources.GetDictionary(PdfName.XObject)?.Get(xobjectName) is not PdfStream xobject)
        {
            return;
        }

        if (xobject.Dictionary.IsType(PdfName.Subtype, PdfName.Form))
        {
            RunForm(xobject, resources, Matrix.FromArray(xobject.Dictionary.GetArray(PdfName.Matrix)).Multiply(_state.Ctm), ref sink, depth);
        }
        else if (sink.CollectsImages && xobject.Dictionary.IsType(PdfName.Subtype, PdfName.Image))
        {
            sink.AddImage(new PdfImage(xobject, xobjectName.Value, UnitSquare(_state.Ctm), isInline: false, resources));
        }
    }

    /// <summary>Runs an annotation appearance stream placed on the page by <paramref name="placement"/>.</summary>
    public void RunAppearance(PdfStream form, Matrix placement, ref TSink sink)
    {
        _state = State.Initial;
        _stack.Clear();
        ResetMarkedContent();
        RunForm(form, PdfDictionary.Empty, placement, ref sink, 0);
    }

    private void RunForm(PdfStream form, PdfDictionary resources, Matrix ctm, ref TSink sink, int depth)
    {
        if (!_activeForms.Add(form))
        {
            return;
        }

        var savedState = _state;
        var savedStack = _stack.Count;
        var savedTm = _tm;
        var savedTlm = _tlm;
        var savedOperands = _operands;
        var savedCount = _count;
        var savedMarkedBase = _markedBase;
        var savedMarkedCount = _marked.Count;
        var savedOverflow = _markedOverflow;
        var savedMarked = _current;
        var savedStream = _contentStream;
        var ownsOperands = false;
        PooledData content = default;
        try
        {
            try
            {
                content = StreamDecoder.DecodePooled(form, _store);
            }
            catch (PdfFormatException)
            {
                return;
            }

            _state.Ctm = ctm;
            _contentStream = form;
            _markedBase = _marked.Count;
            _markedOverflow = 0;
            _operands = _spareOperands.Count > 0 ? _spareOperands.Pop() : new Operand[64];
            ownsOperands = true;
            Run(content.Memory.Span, form.Dictionary.GetDictionary(PdfName.Resources) ?? resources, ref sink, depth + 1);
        }
        finally
        {
            content.Dispose();
            _activeForms.Remove(form);
            _state = savedState;
            if (_stack.Count > savedStack)
            {
                _stack.RemoveRange(savedStack, _stack.Count - savedStack);
            }

            _tm = savedTm;
            _tlm = savedTlm;
            if (ownsOperands && _operands.Length <= MaxSpareOperands)
            {
                _spareOperands.Push(_operands);
            }

            _operands = savedOperands;
            _count = savedCount;
            if (_marked.Count > savedMarkedCount)
            {
                _marked.RemoveRange(savedMarkedCount, _marked.Count - savedMarkedCount);
            }

            _markedBase = savedMarkedBase;
            _markedOverflow = savedOverflow;
            _current = savedMarked;
            _contentStream = savedStream;
        }
    }

    private static PdfRectangle UnitSquare(in Matrix m)
    {
        var (x1, y1) = m.Transform(0, 0);
        var (x2, y2) = m.Transform(1, 0);
        var (x3, y3) = m.Transform(0, 1);
        var (x4, y4) = m.Transform(1, 1);
        return new PdfRectangle(
            Math.Min(Math.Min(x1, x2), Math.Min(x3, x4)),
            Math.Min(Math.Min(y1, y2), Math.Min(y3, y4)),
            Math.Max(Math.Max(x1, x2), Math.Max(x3, x4)),
            Math.Max(Math.Max(y1, y2), Math.Max(y3, y4)));
    }

    /// <summary>
    /// Reads an inline image (BI dictionary ID data EI). The data ends at the declared /L length if that is followed by
    /// EI, otherwise at the first EI that stands alone and is followed by plausible operators.
    /// </summary>
    private void InlineImage(ref Lexer lexer, ReadOnlySpan<byte> data, PdfDictionary resources, ref TSink sink)
    {
        var dictStart = lexer.Position;
        int idAt;
        while (true)
        {
            var kind = lexer.Next();
            if (kind == TokenKind.End)
            {
                return;
            }

            if (kind == TokenKind.Keyword && lexer.Token.SequenceEqual("ID"u8))
            {
                idAt = lexer.TokenStart;
                break;
            }
        }

        var dataStart = Math.Min(lexer.Position + 1, data.Length);
        PdfDictionary? dict = null;
        if (sink.CollectsImages)
        {
            dict = InlineDictionary(data[dictStart..idAt]);
        }

        var declared = dict?.GetInteger("Length", -1) ?? -1;
        int dataEnd;
        if (declared >= 0 && dataStart + declared <= data.Length && EiFollows(data, (int)(dataStart + declared)))
        {
            dataEnd = (int)(dataStart + declared);
            lexer.Position = data[dataEnd..].IndexOf("EI"u8) + dataEnd + 2;
        }
        else
        {
            dataEnd = FindInlineEnd(data, dataStart, out var next);
            lexer.Position = next;
        }

        if (dict is not null)
        {
            var stream = new PdfStream(dict, data[dataStart..dataEnd].ToArray(), 0, 0, _store);
            sink.AddImage(new PdfImage(stream, null, UnitSquare(_state.Ctm), isInline: true, resources));
        }
    }

    private static bool EiFollows(ReadOnlySpan<byte> data, int pos)
    {
        while (pos < data.Length && Chars.IsWhitespace(data[pos]))
        {
            pos++;
        }

        return data[pos..].StartsWith("EI"u8) && (pos + 2 >= data.Length || !Chars.IsRegular(data[pos + 2]));
    }

    private static int FindInlineEnd(ReadOnlySpan<byte> data, int start, out int next)
    {
        var pos = start;
        while (pos < data.Length)
        {
            var at = data[pos..].IndexOf("EI"u8);
            if (at < 0)
            {
                break;
            }

            pos += at;
            var afterOk = pos + 2 >= data.Length || Chars.IsWhitespace(data[pos + 2]);
            if (pos > start && Chars.IsWhitespace(data[pos - 1]) && afterOk && LooksLikeOperators(data[(pos + 2)..]))
            {
                next = pos + 2;
                return pos - 1;
            }

            pos += 2;
        }

        next = data.Length;
        return data.Length;
    }

    private PdfDictionary InlineDictionary(ReadOnlySpan<byte> source)
    {
        var reader = new ObjectReader(source, 0, _store.Names, _store);
        var keys = new List<PdfName>();
        var values = new List<PdfObject>();
        while (reader.ReadObject() is PdfName key)
        {
            if (reader.ReadObject() is not { } value)
            {
                break;
            }

            keys.Add(_store.Names.Intern(InlineKey(key.Value)));
            values.Add(ExpandInlineValue(value));
        }

        return new PdfDictionary([.. keys], [.. values], _store);
    }

    private static string InlineKey(string key) => key switch
    {
        "BPC" => "BitsPerComponent",
        "CS" => "ColorSpace",
        "D" => "Decode",
        "DP" => "DecodeParms",
        "F" => "Filter",
        "H" => "Height",
        "IM" => "ImageMask",
        "I" => "Interpolate",
        "W" => "Width",
        "L" => "Length",
        _ => key,
    };

    private PdfObject ExpandInlineValue(PdfObject value)
    {
        if (value is PdfName name)
        {
            var expanded = name.Value switch
            {
                "G" => "DeviceGray",
                "RGB" => "DeviceRGB",
                "CMYK" => "DeviceCMYK",
                "I" => "Indexed",
                "AHx" => "ASCIIHexDecode",
                "A85" => "ASCII85Decode",
                "LZW" => "LZWDecode",
                "Fl" => "FlateDecode",
                "RL" => "RunLengthDecode",
                "CCF" => "CCITTFaxDecode",
                "DCT" => "DCTDecode",
                _ => null,
            };
            return expanded is null ? name : _store.Names.Intern(expanded);
        }

        if (value is PdfArray array)
        {
            var items = new PdfObject[array.Count];
            for (var i = 0; i < items.Length; i++)
            {
                items[i] = ExpandInlineValue(array[i]);
            }

            return new PdfArray(items, _store);
        }

        return value;
    }

    private static bool LooksLikeOperators(ReadOnlySpan<byte> rest)
    {
        var n = Math.Min(rest.Length, 32);
        for (var i = 0; i < n; i++)
        {
            var c = rest[i];
            if (c > 0x7E || (c < 0x20 && !Chars.IsWhitespace(c)))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct FontLookup(PdfDictionary Resources, byte[] Name, PdfFont Font);

    private readonly record struct Operand(OperandKind Kind, double Number, int Start, int Length);

    private struct State
    {
        public Matrix Ctm;
        public PdfFont? Font;
        public double FontSize;
        public double CharSpacing;
        public double WordSpacing;
        public double HorizontalScale;
        public double Leading;
        public double Rise;

        public static State Initial => new() { Ctm = Matrix.Identity, HorizontalScale = 1, FontSize = 1 };
    }
}
