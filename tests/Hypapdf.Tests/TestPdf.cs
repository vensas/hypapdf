using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Hypapdf.Tests;

/// <summary>Builds small PDFs with a chosen file structure: classic table, cross-reference stream, object streams, updates.</summary>
internal sealed class TestPdf
{
    private readonly SortedDictionary<int, byte[]> _objects = [];
    private readonly HashSet<int> _compressed = [];

    public string Trailer { get; set; } = string.Empty;

    public int Root { get; set; } = 1;

    public static byte[] Ascii(string s) => Encoding.Latin1.GetBytes(s);

    public static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return output.ToArray();
    }

    /// <summary>A document with one page per content string, using Helvetica as /F1 (WinAnsi).</summary>
    public static TestPdf WithPages(params string[] contents)
    {
        var pdf = new TestPdf();
        var kids = string.Join(" ", Enumerable.Range(0, contents.Length).Select(i => $"{10 + (2 * i)} 0 R"));
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R >>");
        pdf.Add(2, $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> >>");
        pdf.Add(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        for (var i = 0; i < contents.Length; i++)
        {
            pdf.Add(10 + (2 * i), $"<< /Type /Page /Parent 2 0 R /Contents {11 + (2 * i)} 0 R >>");
            pdf.AddStream(11 + (2 * i), "", Ascii(contents[i]));
        }

        return pdf;
    }

    public TestPdf Add(int number, string body)
    {
        _objects[number] = Ascii(body);
        return this;
    }

    public TestPdf AddStream(int number, string dict, byte[] data, bool deflate = false)
    {
        if (deflate)
        {
            data = Deflate(data);
            dict += " /Filter /FlateDecode";
        }

        var head = Ascii($"<< {dict} /Length {data.Length} >>\nstream\n");
        _objects[number] = [.. head, .. data, .. Ascii("\nendstream")];
        return this;
    }

    /// <summary>Moves a (non-stream) object into an object stream when written with <see cref="BuildWithXrefStream"/>.</summary>
    public TestPdf Compress(params int[] numbers)
    {
        foreach (var n in numbers)
        {
            _compressed.Add(n);
        }

        return this;
    }

    public byte[] Build(string version = "1.7")
    {
        using var output = new MemoryStream();
        Write(output, $"%PDF-{version}\n%âãÏÓ\n");
        var offsets = new Dictionary<int, long>();
        foreach (var (number, body) in _objects)
        {
            offsets[number] = output.Position;
            Write(output, $"{number} 0 obj\n");
            output.Write(body);
            Write(output, "\nendobj\n");
        }

        var size = _objects.Keys.Max() + 1;
        var xref = output.Position;
        Write(output, $"xref\n0 {size}\n0000000000 65535 f \n");
        for (var n = 1; n < size; n++)
        {
            Write(output, offsets.TryGetValue(n, out var off) ? $"{off:D10} 00000 n \n" : "0000000000 00000 f \n");
        }

        Write(output, $"trailer\n<< /Size {size} /Root {Root} 0 R {Trailer} >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    public byte[] BuildWithXrefStream()
    {
        using var output = new MemoryStream();
        Write(output, "%PDF-1.7\n");
        var offsets = new Dictionary<int, long>();
        foreach (var (number, body) in _objects)
        {
            if (_compressed.Contains(number))
            {
                continue;
            }

            offsets[number] = output.Position;
            Write(output, $"{number} 0 obj\n");
            output.Write(body);
            Write(output, "\nendobj\n");
        }

        var objStm = _objects.Keys.Max() + 1;
        var inStream = new Dictionary<int, int>();
        if (_compressed.Count > 0)
        {
            var header = new StringBuilder();
            var bodies = new MemoryStream();
            var index = 0;
            foreach (var n in _compressed.Order())
            {
                header.Append(CultureInfo.InvariantCulture, $"{n} {bodies.Position} ");
                bodies.Write(_objects[n]);
                bodies.WriteByte((byte)'\n');
                inStream[n] = index++;
            }

            var first = Ascii(header.ToString());
            var content = Deflate([.. first, .. bodies.ToArray()]);
            offsets[objStm] = output.Position;
            Write(output, $"{objStm} 0 obj\n<< /Type /ObjStm /N {_compressed.Count} /First {first.Length} /Filter /FlateDecode /Length {content.Length} >>\nstream\n");
            output.Write(content);
            Write(output, "\nendstream\nendobj\n");
        }

        var xrefNumber = objStm + 1;
        var size = xrefNumber + 1;
        offsets[xrefNumber] = output.Position;
        var rows = new MemoryStream();
        for (var n = 0; n < size; n++)
        {
            if (inStream.TryGetValue(n, out var idx))
            {
                rows.Write([2, (byte)(objStm >> 8), (byte)objStm, (byte)idx]);
            }
            else if (offsets.TryGetValue(n, out var off))
            {
                rows.Write([1, (byte)(off >> 8), (byte)off, 0]);
            }
            else
            {
                rows.Write([0, 0, 0, 0]);
            }
        }

        var raw = rows.ToArray();
        var png = new MemoryStream();
        for (var r = 0; r < raw.Length / 4; r++)
        {
            png.WriteByte(2);
            for (var c = 0; c < 4; c++)
            {
                var up = r > 0 ? raw[((r - 1) * 4) + c] : 0;
                png.WriteByte((byte)(raw[(r * 4) + c] - up));
            }
        }

        var data = Deflate(png.ToArray());
        Write(output, $"{xrefNumber} 0 obj\n<< /Type /XRef /Size {size} /W [1 2 1] /Root {Root} 0 R {Trailer} /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 4 >> /Length {data.Length} >>\nstream\n");
        output.Write(data);
        Write(output, $"\nendstream\nendobj\nstartxref\n{offsets[xrefNumber]}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>Appends an incremental update that replaces or adds objects.</summary>
    public static byte[] Update(byte[] original, Dictionary<int, string> objects, int root = 1)
    {
        var text = Encoding.Latin1.GetString(original);
        var start = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var prev = long.Parse(text[(start + 9)..].Trim().Split('\n')[0], CultureInfo.InvariantCulture);
        using var output = new MemoryStream();
        output.Write(original);
        var offsets = new Dictionary<int, long>();
        foreach (var (number, body) in objects)
        {
            offsets[number] = output.Position;
            Write(output, $"{number} 0 obj\n{body}\nendobj\n");
        }

        var xref = output.Position;
        Write(output, "xref\n");
        foreach (var (number, off) in offsets.OrderBy(o => o.Key))
        {
            Write(output, $"{number} 1\n{off:D10} 00000 n \n");
        }

        var size = Math.Max(objects.Keys.Max() + 1, 100);
        Write(output, $"trailer\n<< /Size {size} /Root {root} 0 R /Prev {prev} >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static void Write(Stream stream, string s) => stream.Write(Ascii(s));
}
