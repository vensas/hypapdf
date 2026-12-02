using System.Diagnostics;
using Hypapdf;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: hypapdf-cli <command> <file.pdf|dir> [args]; commands: text, info, fonts, font, ttf, letters, content, xobjects, object, fields, images, outline, attachments, time, interp, corpus, fuzz (see README.md)");
    return 2;
}

switch (args[0])
{
    case "text":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        Console.Write(pdf.ExtractText(TextOptions(args)));
        return 0;
    }

    case "info":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        Console.WriteLine($"Version:   {pdf.Version}");
        Console.WriteLine($"Pages:     {pdf.PageCount}");
        Console.WriteLine($"Encrypted: {pdf.IsEncrypted}");
        Console.WriteLine($"Repaired:  {pdf.WasRepaired}");
        Console.WriteLine($"Tagged:    {pdf.IsTagged}");
        Console.WriteLine($"Title:     {pdf.Info.Title}");
        Console.WriteLine($"Producer:  {pdf.Info.Producer}");
        Console.WriteLine($"Invoice:   {pdf.ElectronicInvoice}");
        return 0;
    }

    case "fonts":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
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
        using var pdf = await PdfDocument.OpenAsync(args[1]);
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
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        Console.Write(System.Text.Encoding.Latin1.GetString(pdf.Pages[args.Length > 2 ? int.Parse(args[2]) - 1 : 0].GetContentData()));
        return 0;
    }

    case "font":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        var f = pdf.Pages[0].Resources.GetDictionary("Font")!.GetDictionary(args[2])!;
        Console.WriteLine(f);
        if (f.GetStream("ToUnicode") is { } tu)
        {
            Console.WriteLine(System.Text.Encoding.Latin1.GetString(tu.GetData()));
        }

        Console.WriteLine(f.GetDictionary("Encoding"));
        return 0;
    }

    case "time":
    {
        var bytes = File.ReadAllBytes(args[1]);
        for (var run = 0; run < 5; run++)
        {
            var a0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            using var pdf = PdfDocument.Open(bytes);
            var open = sw.Elapsed.TotalMilliseconds;
            _ = pdf.PageCount;
            var pages = sw.Elapsed.TotalMilliseconds;
            long content = 0;
            foreach (var page in pdf.Pages)
            {
                content += page.GetContentData().Length;
            }

            var decode = sw.Elapsed.TotalMilliseconds;
            var a1 = GC.GetAllocatedBytesForCurrentThread();
            long chars = 0;
            foreach (var page in pdf.Pages)
            {
                chars += page.ExtractText().Length;
            }

            var text = sw.Elapsed.TotalMilliseconds;
            var a2 = GC.GetAllocatedBytesForCurrentThread();
            Console.WriteLine($"open {open:F1} pages {pages - open:F1} decode {decode - pages:F1} ({content / 1048576.0:F1} MiB) text {text - decode:F1} ms ({chars} chars) alloc open+decode {(a1 - a0) / 1048576.0:F1} MiB text {(a2 - a1) / 1048576.0:F1} MiB, gen0 {GC.CollectionCount(0)}");
            sw.Restart();
            long layoutChars = 0;
            foreach (var page in pdf.Pages)
            {
                layoutChars += page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder }).Length;
            }

            Console.WriteLine($"  reading order {sw.Elapsed.TotalMilliseconds:F1} ms ({layoutChars} chars)");
            if (pdf.IsTagged)
            {
                sw.Restart();
                long structureChars = 0;
                foreach (var page in pdf.Pages)
                {
                    structureChars += page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.StructureOrder }).Length;
                }

                Console.WriteLine($"  structure order {sw.Elapsed.TotalMilliseconds:F1} ms ({structureChars} chars)");
            }
        }

        return 0;
    }

    case "interp":
    {
        using var pdf = PdfDocument.Open(File.ReadAllBytes(args[1]));
        var contents = pdf.Pages.Select(p => (p, p.GetContentData())).ToArray();
        for (var run = 0; run < 5; run++)
        {
            var sw = Stopwatch.StartNew();
            foreach (var (page, data) in contents)
            {
                var sink = new Hypapdf.Text.NullSink();
                new Hypapdf.Text.ContentInterpreter<Hypapdf.Text.NullSink>(pdf).Run(data, page.Resources, ref sink);
            }

            var nullSink = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            foreach (var (page, data) in contents)
            {
                var sink = new Hypapdf.Text.TextSink(1024, new PdfTextOptions());
                new Hypapdf.Text.ContentInterpreter<Hypapdf.Text.TextSink>(pdf).Run(data, page.Resources, ref sink);
                sink.Finish();
            }

            var text = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            foreach (var (_, data) in contents)
            {
                var lexer = new Hypapdf.Internal.Lexer(data);
                while (lexer.Next() != Hypapdf.Internal.TokenKind.End)
                {
                }
            }

            Console.WriteLine($"lex {sw.Elapsed.TotalMilliseconds:F1} ms, interpret(null) {nullSink:F1} ms, interpret(text) {text:F1} ms, {contents.Sum(c => c.Item2.Length) / 1048576.0:F1} MiB");
        }

        return 0;
    }

    case "ttf":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        var f = pdf.Pages[0].Resources.GetDictionary("Font")!.GetDictionary(args[2])!;
        var d = f.GetArray("DescendantFonts")!.Get(0) as PdfDictionary;
        var file = d!.GetDictionary("FontDescriptor")!.GetStream("FontFile2")!.GetData();
        Console.WriteLine($"font program {file.Length} bytes, head {Convert.ToHexString(file.AsSpan(0, 16))}");
        var map = Hypapdf.Fonts.TrueTypeCmap.GlyphToUnicode(file);
        Console.WriteLine($"glyphs mapped: {map?.Count}");
        if (d.Get("CIDToGIDMap") is PdfStream c2g)
        {
            Console.WriteLine($"cid2gid: {Convert.ToHexString(c2g.GetData().AsSpan(0, Math.Min(64, c2g.GetData().Length)))}");
        }

        return 0;
    }

    case "fuzz":
    {
        var files = Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray();
        var iterations = args.Length > 2 ? int.Parse(args[2]) : 2000;
        var random = new Random(args.Length > 3 ? int.Parse(args[3]) : 12345);
        var unexpected = 0;
        var slow = 0;
        for (var i = 0; i < iterations; i++)
        {
            var file = files[random.Next(files.Length)];
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length == 0)
            {
                continue;
            }

            var mutations = random.Next(1, 20);
            for (var m = 0; m < mutations; m++)
            {
                var at = random.Next(bytes.Length);
                switch (random.Next(4))
                {
                    case 0: bytes[at] = (byte)random.Next(256); break;
                    case 1: bytes[at] = (byte)"0123456789[]<>()/ \n"[random.Next(19)]; break;
                    case 2: Array.Resize(ref bytes, Math.Max(1, at)); break;
                    default: bytes[at] ^= (byte)(1 << random.Next(8)); break;
                }

                if (bytes.Length == 0)
                {
                    break;
                }
            }

            var sw = Stopwatch.StartNew();
            try
            {
                using var pdf = PdfDocument.Open(bytes);
                _ = pdf.Info.Title;
                _ = pdf.ElectronicInvoice;
                foreach (var attachment in pdf.EmbeddedFiles)
                {
                    _ = attachment.GetData();
                }

                foreach (var page in pdf.Pages)
                {
                    page.ExtractText();
                    _ = page.GetLetters().Count;
                    _ = page.GetTextBlocks().Count;
                    page.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.StructureOrder, IncludeArtifacts = false });
                    _ = pdf.FormFields.Count;
                    _ = pdf.Outlines.Count;
                    _ = page.GetLinks().Count;
                    foreach (var image in page.GetImages())
                    {
                        _ = image.ToPng();
                    }
                }
            }
            catch (PdfException)
            {
            }
            catch (Exception e)
            {
                unexpected++;
                Console.WriteLine($"UNEXPECTED {Path.GetFileName(file)} iteration {i}: {e.GetType().Name}: {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Hypapdf"))}");
            }

            if (sw.ElapsedMilliseconds > 2000)
            {
                slow++;
                Console.WriteLine($"SLOW {Path.GetFileName(file)} iteration {i}: {sw.ElapsedMilliseconds} ms");
                File.WriteAllBytes($"slow-{i}.pdf", bytes);
            }
        }

        Console.WriteLine($"{iterations} iterations, {unexpected} unexpected exceptions, {slow} slow");
        return unexpected == 0 ? 0 : 1;
    }

    case "xobjects":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        var page = pdf.Pages[int.Parse(args[2]) - 1];
        var xobjects = page.Resources.GetDictionary("XObject");
        foreach (var (name, _) in xobjects ?? PdfDictionary.Empty)
        {
            var form = xobjects!.GetStream(name.Value)!;
            Console.WriteLine($"{name} {form.Dictionary.GetName("Subtype")} fonts: {form.Dictionary.GetDictionary("Resources")?.GetDictionary("Font")}");
            if (form.Dictionary.GetName("Subtype") == "Form")
            {
                Console.WriteLine(System.Text.Encoding.Latin1.GetString(form.GetData()).Substring(0, Math.Min(400, form.GetData().Length)));
            }
        }

        return 0;
    }

    case "object":
    {
        using var pdf = await PdfDocument.OpenAsync(args[1]);
        var obj = pdf.GetObject(int.Parse(args[2]));
        Console.WriteLine(obj);
        if (obj is PdfStream stream && args.Length > 3)
        {
            Console.WriteLine(System.Text.Encoding.Latin1.GetString(stream.GetData()));
        }

        return 0;
    }

    case "fields":
    {
        var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray() : [args[1]];
        foreach (var file in files)
        {
            try
            {
                using var pdf = await PdfDocument.OpenAsync(file);
                foreach (var f in pdf.FormFields)
                {
                    Console.WriteLine($"{Path.GetFileName(file)}\t{f.FullName}\t{f.Type}\t{f.Value?.Replace('\n', ' ').Replace('\r', ' ')}");
                }
            }
            catch (PdfException)
            {
            }
        }

        return 0;
    }

    case "images":
    {
        var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray() : [args[1]];
        foreach (var file in files)
        {
            try
            {
                using var pdf = await PdfDocument.OpenAsync(file);
                var count = 0;
                var png = 0;
                foreach (var page in pdf.Pages)
                {
                    foreach (var image in page.GetImages())
                    {
                        count++;
                        if (image.Format == PdfImageFormat.Raw && image.ToPng() is not null)
                        {
                            png++;
                        }
                    }
                }

                Console.WriteLine($"{Path.GetFileName(file)}\t{count}\t{png}");
            }
            catch (PdfException)
            {
            }
        }

        return 0;
    }

    case "outline":
    {
        var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray() : [args[1]];
        foreach (var file in files)
        {
            try
            {
                using var pdf = await PdfDocument.OpenAsync(file);
                void Print(IReadOnlyList<PdfOutlineItem> items)
                {
                    foreach (var item in items)
                    {
                        Console.WriteLine($"{Path.GetFileName(file)}\t{item.Title.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')}\t{item.PageNumber}");
                        Print(item.Children);
                    }
                }

                Print(pdf.Outlines);
            }
            catch (PdfException)
            {
            }
        }

        return 0;
    }

    case "attachments":
    {
        var extract = Array.IndexOf(args, "--extract") is var at and >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        var files = Directory.Exists(args[1]) ? Directory.GetFiles(args[1], "*.pdf").Order(StringComparer.Ordinal).ToArray() : [args[1]];
        foreach (var file in files)
        {
            try
            {
                using var pdf = await PdfDocument.OpenAsync(file);
                var attachments = pdf.EmbeddedFiles.Select(f => (File: f, Page: ""))
                    .Concat(pdf.Pages.SelectMany(p => p.GetFileAttachments()).Select(a => (a.File, Page: $"\tpage {a.PageNumber}")));
                foreach (var (attachment, page) in attachments)
                {
                    var data = attachment.GetData();
                    Console.WriteLine($"{Path.GetFileName(file)}\t{attachment.FileName}\t{attachment.MimeType}\t{attachment.Relationship}\t{data.Length}{page}");
                    if (extract is not null && attachment.FileName.Length > 0)
                    {
                        Directory.CreateDirectory(extract);
                        await File.WriteAllBytesAsync(Path.Combine(extract, attachment.FileName), data);
                    }
                }
            }
            catch (PdfException e)
            {
                Console.Error.WriteLine($"{Path.GetFileName(file)}\t{e.Message}");
            }
        }

        return 0;
    }

    case "corpus":
    {
        var outDir = Array.IndexOf(args, "--out") is var outAt and >= 0 && outAt + 1 < args.Length ? args[outAt + 1] : null;
        var corpusOptions = TextOptions(args);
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
                using var pdf = await PdfDocument.OpenAsync(file);
                var text = pdf.ExtractText(corpusOptions);
                if (outDir is not null)
                {
                    File.WriteAllText(Path.Combine(outDir, Path.GetFileNameWithoutExtension(file) + ".txt"), text);
                }

                Console.WriteLine($"ok   {sw.Elapsed.TotalMilliseconds,8:F1} ms {pdf.PageCount,5} p {text.Length,9} c {(pdf.WasRepaired ? "R" : " ")}{(pdf.IsTagged ? "T" : " ")} {Path.GetFileName(file)}");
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

static PdfTextOptions TextOptions(string[] args) => new()
{
    Layout = args.Contains("--structure") ? PdfTextLayout.StructureOrder
        : args.Contains("--layout") ? PdfTextLayout.ReadingOrder
        : PdfTextLayout.ContentOrder,
    IncludeArtifacts = !args.Contains("--no-artifacts"),
};
