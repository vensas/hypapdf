using System.Diagnostics;
using Hypapdf;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: hypapdf text <file.pdf> | info <file.pdf> | corpus <dir> [--out <dir>]");
    return 2;
}

switch (args[0])
{
    case "text":
    {
        using var pdf = PdfDocument.Open(args[1]);
        Console.Write(pdf.ExtractText());
        return 0;
    }

    case "info":
    {
        using var pdf = PdfDocument.Open(args[1]);
        Console.WriteLine($"Version:   {pdf.Version}");
        Console.WriteLine($"Pages:     {pdf.PageCount}");
        Console.WriteLine($"Encrypted: {pdf.IsEncrypted}");
        Console.WriteLine($"Repaired:  {pdf.WasRepaired}");
        Console.WriteLine($"Title:     {pdf.Info.Title}");
        Console.WriteLine($"Producer:  {pdf.Info.Producer}");
        return 0;
    }

    case "fonts":
    {
        using var pdf = PdfDocument.Open(args[1]);
        foreach (var page in pdf.Pages)
        {
            var fonts = page.Resources.GetDictionary("Font");
            if (fonts is null)
            {
                continue;
            }

            foreach (var (name, _) in fonts)
            {
                var f = fonts.GetDictionary(name.Value)!;
                var d = f.GetArray("DescendantFonts")?.Get(0) as PdfDictionary;
                var fd = (d ?? f).GetDictionary("FontDescriptor");
                var file = fd is null ? "-" : fd.ContainsKey("FontFile") ? "FontFile" : fd.ContainsKey("FontFile2") ? "FontFile2" : fd.ContainsKey("FontFile3") ? "FontFile3/" + fd.GetStream("FontFile3")!.Dictionary.GetName("Subtype") : "none";
                var enc = f.Get("Encoding");
                Console.WriteLine($"p{page.Number} {name} {f.GetName("Subtype")} {f.GetName("BaseFont")} enc={(enc is PdfDictionary ed ? "dict:" + ed.GetName("BaseEncoding") + (ed.ContainsKey("Differences") ? "+diff" : "") : enc)} tounicode={f.ContainsKey("ToUnicode")} file={file} flags={fd?.GetInteger("Flags")} {(d is null ? "" : $"cid={d.GetName("Subtype")} c2g={d.Get("CIDToGIDMap")} ord={d.GetDictionary("CIDSystemInfo")?.GetText("Ordering")}")}");
            }
        }

        return 0;
    }

    case "letters":
    {
        using var pdf = PdfDocument.Open(args[1]);
        foreach (var page in pdf.Pages)
        {
            foreach (var l in page.GetLetters().Take(40))
            {
                Console.WriteLine($"p{page.Number} '{l.Value}' ({string.Join(",", l.Value.Select(c => ((int)c).ToString("X4")))}) x={l.X:F1} y={l.Y:F1} w={l.Width:F2} size={l.FontSize:F1} {l.FontName}");
            }
        }

        return 0;
    }

    case "content":
    {
        using var pdf = PdfDocument.Open(args[1]);
        Console.Write(System.Text.Encoding.Latin1.GetString(pdf.Pages[args.Length > 2 ? int.Parse(args[2]) - 1 : 0].GetContentData()));
        return 0;
    }

    case "font":
    {
        using var pdf = PdfDocument.Open(args[1]);
        var f = pdf.Pages[0].Resources.GetDictionary("Font")!.GetDictionary(args[2])!;
        Console.WriteLine(f);
        if (f.GetStream("ToUnicode") is { } tu)
        {
            Console.WriteLine(System.Text.Encoding.Latin1.GetString(tu.GetData()));
        }

        Console.WriteLine(f.GetDictionary("Encoding"));
        return 0;
    }

    case "corpus":
    {
        var outDir = args.Length > 3 && args[2] == "--out" ? args[3] : null;
        if (outDir is not null)
        {
            Directory.CreateDirectory(outDir);
        }

        var files = Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray();
        var failed = 0;
        var total = Stopwatch.StartNew();
        foreach (var file in files)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var pdf = PdfDocument.Open(file);
                var text = pdf.ExtractText();
                if (outDir is not null)
                {
                    File.WriteAllText(Path.Combine(outDir, Path.GetFileNameWithoutExtension(file) + ".txt"), text);
                }

                Console.WriteLine($"ok   {sw.Elapsed.TotalMilliseconds,8:F1} ms {pdf.PageCount,5} p {text.Length,9} c {(pdf.WasRepaired ? "R" : " ")} {Path.GetFileName(file)}");
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"FAIL {sw.Elapsed.TotalMilliseconds,8:F1} ms {Path.GetFileName(file)}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        Console.WriteLine($"{files.Length} files, {failed} failed, {total.Elapsed.TotalSeconds:F2} s");
        return 0;
    }

    default:
        Console.Error.WriteLine($"unknown command {args[0]}");
        return 2;
}
