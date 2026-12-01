using System.Diagnostics;
using System.Globalization;

namespace Benchmarks;

/// <summary>What one library implements for the benchmark.</summary>
public interface IPdfLibrary
{
    string Name { get; }

    /// <summary>Opens the document and returns its page count.</summary>
    int Open(byte[] pdf);

    /// <summary>Extracts the text of every page and returns the number of non-whitespace characters.</summary>
    long ExtractText(byte[] pdf);

    /// <summary>Extracts every page on all processors, or returns -1 if the library cannot do that safely.</summary>
    long ExtractTextParallel(byte[] pdf) => -1;
}

/// <summary>
/// The shared command line: <c>--task open|text|text-parallel --corpus &lt;dir|file&gt; [--runs n] [--list]</c>.
/// Files are read into memory first; each run processes every file once. The best run is reported, with the
/// bytes allocated by it.
/// </summary>
public static class Runner
{
    public static int Main(IPdfLibrary library, string[] args)
    {
        var task = Arg(args, "--task") ?? "text";
        var corpus = Arg(args, "--corpus") ?? throw new ArgumentException("--corpus <dir|file> is required");
        var runs = int.Parse(Arg(args, "--runs") ?? "5", CultureInfo.InvariantCulture);
        var perFile = args.Contains("--list");
        var paths = Directory.Exists(corpus)
            ? Directory.GetFiles(corpus, "*.pdf").Order(StringComparer.Ordinal).ToArray()
            : [corpus];
        var files = paths.Select(File.ReadAllBytes).ToArray();
        var bytes = files.Sum(f => (long)f.Length);

        Func<byte[], long> op = task switch
        {
            "open" => pdf => library.Open(pdf),
            "text" => library.ExtractText,
            "text-parallel" => library.ExtractTextParallel,
            _ => throw new ArgumentException($"unknown task {task}"),
        };

        var failures = new List<string>();
        var results = new long[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            try
            {
                results[i] = op(files[i]);
            }
            catch (Exception e)
            {
                results[i] = -1;
                failures.Add($"{Path.GetFileName(paths[i])}: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
            }
        }

        if (results.All(r => r == -1) && failures.Count == 0)
        {
            return 3;
        }

        var best = TimeSpan.MaxValue;
        var bestAlloc = 0L;
        var perFileTimes = new double[files.Length];
        for (var run = 0; run < runs; run++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var alloc = GC.GetTotalAllocatedBytes(precise: true);
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < files.Length; i++)
            {
                if (results[i] < 0)
                {
                    continue;
                }

                var start = sw.Elapsed;
                op(files[i]);
                perFileTimes[i] = run == 0 ? (sw.Elapsed - start).TotalMilliseconds : Math.Min(perFileTimes[i], (sw.Elapsed - start).TotalMilliseconds);
            }

            sw.Stop();
            if (sw.Elapsed < best)
            {
                best = sw.Elapsed;
                bestAlloc = GC.GetTotalAllocatedBytes(precise: true) - alloc;
            }
        }

        var ok = results.Count(r => r >= 0);
        if (ok == 0)
        {
            Console.WriteLine($"{library.Name,-12} {task,-14} failed on every file");
            foreach (var failure in failures.Take(3))
            {
                Console.WriteLine($"  failed: {failure}");
            }

            return 1;
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{library.Name,-12} {task,-14} {best.TotalMilliseconds,10:F1} ms  {bytes / 1048576.0 / best.TotalSeconds,8:F1} MiB/s  alloc {bestAlloc / 1048576.0,9:F1} MiB  files {ok}/{files.Length}  chars {results.Where(r => r > 0).Sum()}"));
        if (perFile)
        {
            for (var i = 0; i < files.Length; i++)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {perFileTimes[i],9:F2} ms  {results[i],9}  {Path.GetFileName(paths[i])}"));
            }
        }

        foreach (var failure in failures.Take(20))
        {
            Console.WriteLine($"  failed: {failure}");
        }

        if (failures.Count > 20)
        {
            Console.WriteLine($"  ... {failures.Count - 20} more failures");
        }

        return 0;
    }

    public static long CountNonWhitespace(string text)
    {
        var n = 0L;
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                n++;
            }
        }

        return n;
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
