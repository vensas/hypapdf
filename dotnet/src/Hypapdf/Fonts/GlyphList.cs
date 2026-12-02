using System.Globalization;
using System.Text;

namespace Hypapdf.Fonts;

/// <summary>Maps glyph names to Unicode: the Adobe Glyph List, the ITC Zapf Dingbats list and the uniXXXX / uXXXX conventions.</summary>
internal static class GlyphList
{
    private static readonly Lazy<Dictionary<string, string>> Standard = new(() => Load("Hypapdf.glyphlist.txt"));
    private static readonly Lazy<Dictionary<string, string>> Dingbats = new(() => Load("Hypapdf.zapfdingbats.txt"));

    public static string? ToUnicode(string name, bool dingbats = false)
    {
        if (name.Length == 0)
        {
            return null;
        }

        if (dingbats && Dingbats.Value.TryGetValue(name, out var d))
        {
            return d;
        }

        if (Standard.Value.TryGetValue(name, out var value))
        {
            return value;
        }

        return Derive(name, dingbats);
    }

    private static string? Derive(string name, bool dingbats)
    {
        var dot = name.IndexOf('.');
        if (dot > 0)
        {
            return ToUnicode(name[..dot], dingbats);
        }

        if (dot == 0)
        {
            return null;
        }

        if (name.Contains('_'))
        {
            var sb = new StringBuilder();
            foreach (var part in name.Split('_'))
            {
                var mapped = ToUnicode(part, dingbats);
                if (mapped is null)
                {
                    return null;
                }

                sb.Append(mapped);
            }

            return sb.ToString();
        }

        if (name.StartsWith("uni", StringComparison.Ordinal) && name.Length >= 7 && (name.Length - 3) % 4 == 0)
        {
            var sb = new StringBuilder();
            for (var i = 3; i < name.Length; i += 4)
            {
                if (!int.TryParse(name.AsSpan(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) || code is >= 0xD800 and <= 0xDFFF)
                {
                    return null;
                }

                sb.Append((char)code);
            }

            return sb.ToString();
        }

        if (name[0] == 'u' && name.Length is >= 5 and <= 7 &&
            int.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var codePoint) &&
            codePoint <= 0x10FFFF && codePoint is < 0xD800 or > 0xDFFF)
        {
            return char.ConvertFromUtf32(codePoint);
        }

        return null;
    }

    private static Dictionary<string, string> Load(string resource)
    {
        var map = new Dictionary<string, string>(4500, StringComparer.Ordinal);
        using var stream = typeof(GlyphList).Assembly.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return map;
        }

        using var reader = new StreamReader(stream, Encoding.ASCII);
        while (reader.ReadLine() is { } line)
        {
            var semicolon = line.IndexOf(';');
            if (semicolon <= 0)
            {
                continue;
            }

            var sb = new StringBuilder(2);
            foreach (var hex in line[(semicolon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                sb.Append((char)int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
            }

            map.TryAdd(line[..semicolon], sb.ToString());
        }

        return map;
    }
}
